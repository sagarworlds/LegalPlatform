using System.Text;
using Auditing;
using Contracts;
using DocumentService.Domain;
using DocumentService.Endpoints;
using DocumentService.Files;
using DocumentService.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

public class DocumentEndpointsTests : IDisposable
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();

    private readonly SqliteDatabase<DocumentDbContext> _database;
    private readonly FakeDocumentStorage _storage = new();
    private readonly FakeEventBus _bus = new();
    private readonly IAuditPublisher _audit;
    private readonly UserContext _user = TestUsers.Create(TenantA, Roles.Attorney);

    public DocumentEndpointsTests()
    {
        _audit = TestAudit.For(_bus, "DocumentService");
        _database = new SqliteDatabase<DocumentDbContext>(_bus);
    }

    public void Dispose()
    {
        _database.Dispose();
        _bus.AssertNothingLeftUnsaved();
    }

    private async Task<HttpResponseSnapshot> UploadAsync(string fileName = "contract.pdf", string content = "version one", string title = "Master agreement", UserContext? user = null)
    {
        using var db = _database.NewContext();
        var result = await DocumentEndpoints.UploadDocumentAsync(
            user ?? _user, TestHttp.NewContext(), TestHttp.File(fileName, content), title, "Contract", db, _storage, _bus, _audit, NullLoggerFactory.Instance);
        return await TestHttp.ExecuteAsync(result);
    }

    private async Task<HttpResponseSnapshot> UploadVersionAsync(UserContext user, Guid documentId, string content)
    {
        using var db = _database.NewContext();
        var result = await DocumentEndpoints.UploadNewVersionAsync(
            documentId, user, TestHttp.NewContext(), TestHttp.File("contract.pdf", content), "revised", db, _storage, _bus, _audit, NullLoggerFactory.Instance);
        return await TestHttp.ExecuteAsync(result);
    }

    private async Task<HttpResponseSnapshot> MetadataAsync(UserContext user, Guid documentId)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await DocumentEndpoints.GetMetadataAsync(documentId, user, db));
    }

    [Fact]
    public async Task Upload_saves_the_document_the_blob_and_audits_it()
    {
        var response = await UploadAsync();

        response.StatusCode.Should().Be(200, response.Body);
        _storage.Blobs.Should().ContainSingle();
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().ContainSingle(e => e.Action == "Upload");

        using var db = _database.NewContext();
        var version = await db.DocumentVersions.SingleAsync();
        version.VersionNumber.Should().Be(1);
        version.IsCurrent.Should().BeTrue();
        version.SHA256Hash.Should().HaveLength(64);
    }

    private async Task<HttpResponseSnapshot> ListAsync(UserContext user, int? from = null, int? size = null)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await DocumentEndpoints.ListDocumentsAsync(from, size, user, db));
    }

    [Fact]
    public async Task A_version_is_serialized_with_the_field_names_clients_read()
    {
        // System.Text.Json camel-cases an acronym followed by digits oddly ("SHA256Hash" becomes "shA256Hash"), so the
        // property is named Sha256Hash to produce the plain "sha256Hash" the portal's model reads.
        await UploadAsync();

        var response = await ListAsync(_user);

        var version = response.Json.EnumerateArray().Single().GetProperty("currentVersion");
        version.GetProperty("sha256Hash").GetString().Should().HaveLength(64);
        version.GetProperty("mimeType").GetString().Should().NotBeNullOrEmpty();
        version.GetProperty("fileSize").GetInt64().Should().BeGreaterThan(0);
        response.Body.Should().NotContain("shA256Hash");
    }

    [Fact]
    public async Task The_list_shows_each_document_with_only_its_current_version()
    {
        var first = (await UploadAsync(title: "First")).Json.GetProperty("documentId").GetGuid();
        await UploadVersionAsync(_user, first, "second version");
        await UploadAsync(fileName: "other.pdf", title: "Second");

        var response = await ListAsync(_user);

        response.StatusCode.Should().Be(200, response.Body);
        var documents = response.Json.EnumerateArray().ToList();
        documents.Should().HaveCount(2);
        var listed = documents.Single(d => d.GetProperty("id").GetGuid() == first);
        listed.GetProperty("currentVersion").GetProperty("versionNumber").GetInt32().Should().Be(2);
        response.Body.Should().NotContainEquivalentOf("storagePath");
    }

    [Fact]
    public async Task The_list_only_contains_the_callers_tenant_and_pages_newest_first()
    {
        await UploadAsync(title: "Older");
        await Task.Delay(5);
        await UploadAsync(fileName: "b.pdf", title: "Newer");

        (await ListAsync(TestUsers.Create(TenantB, Roles.Attorney))).Json.GetArrayLength().Should().Be(0);

        var titles = (await ListAsync(_user)).Json.EnumerateArray().Select(d => d.GetProperty("title").GetString()).ToList();
        titles.Should().Equal("Newer", "Older");

        var secondPage = await ListAsync(_user, from: 1, size: 1);
        secondPage.Json.EnumerateArray().Select(d => d.GetProperty("title").GetString()).Should().Equal("Older");
    }

    [Fact]
    public async Task Upload_and_new_versions_announce_the_document_for_search()
    {
        var documentId = (await UploadAsync(title: "Master agreement")).Json.GetProperty("documentId").GetGuid();
        await UploadVersionAsync(_user, documentId, "version two");

        var events = _bus.Of<DocumentVersionUploadedIntegrationEvent>();
        events.Select(e => e.VersionNumber).Should().Equal(1, 2);
        events.Should().OnlyContain(e => e.DocumentId == documentId && e.TenantId == TenantA && e.Title == "Master agreement" && e.Category == "Contract");
    }

    [Fact]
    public async Task Downloading_commits_its_audit_event_even_though_no_data_changed()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();

        using (var db = _database.NewContext())
        {
            await TestHttp.ExecuteAsync(await DocumentEndpoints.DownloadCurrentVersionAsync(documentId, _user, TestHttp.NewContext(), db, _storage, _audit, NullLoggerFactory.Instance));
        }

        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().Contain(e => e.Action == "Download",
            "the audit event must be saved with the request or the outbox never sends it");
    }

    [Fact]
    public async Task Metadata_is_serializable_exposes_the_current_version_and_hides_the_storage_key()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();

        var response = await MetadataAsync(_user, documentId);

        response.StatusCode.Should().Be(200, response.Body);
        response.Json.GetProperty("currentVersion").GetProperty("versionNumber").GetInt32().Should().Be(1);
        response.Body.Should().NotContainEquivalentOf("storagePath");
    }

    [Fact]
    public async Task A_new_version_becomes_the_only_current_version()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();

        var response = await UploadVersionAsync(_user, documentId, "version two");

        response.StatusCode.Should().Be(200, response.Body);
        _storage.Blobs.Should().HaveCount(2);

        using var db = _database.NewContext();
        var versions = await db.DocumentVersions.OrderBy(v => v.VersionNumber).ToListAsync();
        versions.Select(v => (v.VersionNumber, v.IsCurrent)).Should().Equal((1, false), (2, true));

        (await MetadataAsync(_user, documentId)).Json
            .GetProperty("currentVersion").GetProperty("versionNumber").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task Version_history_lists_every_version_newest_first()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();
        await UploadVersionAsync(_user, documentId, "version two");

        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await DocumentEndpoints.GetDocumentVersionsAsync(documentId, _user, db));

        response.Json.EnumerateArray().Select(v => v.GetProperty("versionNumber").GetInt32()).Should().Equal(2, 1);
    }

    [Fact]
    public async Task Download_returns_the_current_versions_content()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();
        await UploadVersionAsync(_user, documentId, "version two");

        using var db = _database.NewContext();
        var result = await DocumentEndpoints.DownloadCurrentVersionAsync(documentId, _user, TestHttp.NewContext(), db, _storage, _audit, NullLoggerFactory.Instance);
        var response = await TestHttp.ExecuteAsync(result);

        response.StatusCode.Should().Be(200);
        response.Body.Should().Be("version two");
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().Contain(e => e.Action == "Download");
    }

    [Fact]
    public async Task Another_tenant_cannot_add_a_version_or_read_the_document()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();
        var outsider = TestUsers.Create(TenantB, Roles.Attorney);
        var blobsBefore = _storage.Blobs.Count;

        (await UploadVersionAsync(outsider, documentId, "hijack")).StatusCode.Should().Be(404);
        (await MetadataAsync(outsider, documentId)).StatusCode.Should().Be(404);
        _storage.Blobs.Should().HaveCount(blobsBefore, "a refused upload must not store anything");
    }

    private async Task<HttpResponseSnapshot> VersionsAsync(UserContext user, Guid documentId)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await DocumentEndpoints.GetDocumentVersionsAsync(documentId, user, db));
    }

    private async Task<HttpResponseSnapshot> DownloadAsync(UserContext user, Guid documentId)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await DocumentEndpoints.DownloadCurrentVersionAsync(documentId, user, TestHttp.NewContext(), db, _storage, _audit, NullLoggerFactory.Instance));
    }

    private async Task<HttpResponseSnapshot> DownloadVersionAsync(UserContext user, Guid documentId, Guid versionId)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await DocumentEndpoints.DownloadSpecificVersionAsync(documentId, versionId, user, TestHttp.NewContext(), db, _storage, _audit, NullLoggerFactory.Instance));
    }

    [Fact]
    public async Task A_client_lists_only_the_documents_they_uploaded()
    {
        var client = TestUsers.Create(TenantA, Roles.Client);
        await UploadAsync(title: "Firm memo");
        await UploadAsync(fileName: "mine.pdf", title: "My statement", user: client);

        var listed = (await ListAsync(client)).Json.EnumerateArray().Select(d => d.GetProperty("title").GetString());

        listed.Should().Equal("My statement");
    }

    [Fact]
    public async Task A_client_cannot_read_or_add_to_a_document_they_did_not_upload()
    {
        var uploaded = (await UploadAsync()).Json;
        var documentId = uploaded.GetProperty("documentId").GetGuid();
        var client = TestUsers.Create(TenantA, Roles.Client);
        var blobsBefore = _storage.Blobs.Count;

        (await MetadataAsync(client, documentId)).StatusCode.Should().Be(404);
        (await VersionsAsync(client, documentId)).Json.GetArrayLength().Should().Be(0);
        (await DownloadAsync(client, documentId)).StatusCode.Should().Be(404);
        (await DownloadVersionAsync(client, documentId, uploaded.GetProperty("versionId").GetGuid())).StatusCode.Should().Be(404);
        (await UploadVersionAsync(client, documentId, "hijack")).StatusCode.Should().Be(404);

        _storage.Blobs.Should().HaveCount(blobsBefore, "a refused upload must not store anything");
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().OnlyContain(e => e.Action == "Upload");
    }

    [Fact]
    public async Task A_client_keeps_their_own_document_when_staff_add_a_version()
    {
        var client = TestUsers.Create(TenantA, Roles.Client);
        var documentId = (await UploadAsync(user: client)).Json.GetProperty("documentId").GetGuid();

        await UploadVersionAsync(_user, documentId, "reviewed by the firm");

        (await VersionsAsync(client, documentId)).Json.GetArrayLength().Should().Be(2);
        (await DownloadAsync(client, documentId)).Body.Should().Be("reviewed by the firm");
        _bus.Of<DocumentVersionUploadedIntegrationEvent>().Should().OnlyContain(e => e.OwnerId == client.UserId,
            "search must keep showing it to its owner, whoever uploaded the latest version");
    }

    [Theory]
    [InlineData(Roles.ComplianceOfficer)]
    [InlineData(Roles.Paralegal)]
    public async Task Staff_and_compliance_officers_read_documents_others_uploaded(string role)
    {
        var documentId = (await UploadAsync(user: TestUsers.Create(TenantA, Roles.Client))).Json.GetProperty("documentId").GetGuid();
        var reader = TestUsers.Create(TenantA, role);

        (await ListAsync(reader)).Json.GetArrayLength().Should().Be(1);
        (await DownloadAsync(reader, documentId)).StatusCode.Should().Be(200);
    }

    [Fact]
    public async Task A_failed_save_removes_the_uploaded_blob()
    {
        using var db = _database.NewContext();

        // A null title violates the NOT NULL column, so SaveChanges fails after the blob has been written.
        var upload = () => DocumentEndpoints.UploadDocumentAsync(
            _user, TestHttp.NewContext(), TestHttp.File("contract.pdf", "x"), title: null!, "Contract", db, _storage, _bus, _audit, NullLoggerFactory.Instance);

        await upload.Should().ThrowAsync<DbUpdateException>();
        _storage.Blobs.Should().BeEmpty("the blob would otherwise be orphaned");
        _bus.Published.Should().BeEmpty("nothing was saved, so nothing should be audited or announced");
        _bus.Discarded.Should().HaveCount(2, "the search event and the audit event were staged, then dropped with the failed save");
    }

    [Fact]
    public async Task A_failed_save_still_reports_the_original_error_when_cleanup_also_fails()
    {
        _storage.FailDeletes = true;
        using var db = _database.NewContext();

        var upload = () => DocumentEndpoints.UploadDocumentAsync(
            _user, TestHttp.NewContext(), TestHttp.File("contract.pdf", "x"), title: null!, "Contract", db, _storage, _bus, _audit, NullLoggerFactory.Instance);

        await upload.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Directory_parts_in_the_uploaded_file_name_never_reach_the_storage_key()
    {
        await UploadAsync(fileName: "../../etc/passwd.pdf");

        _storage.Blobs.Keys.Single().Should().NotContain("..").And.EndWith("_passwd.pdf");
        using var db = _database.NewContext();
        (await db.DocumentVersions.SingleAsync()).FileName.Should().Be("passwd.pdf");
    }

    [Theory]
    [InlineData("evidence.pdf", "text/html", "application/pdf")]
    [InlineData("page.html", "text/html", "application/octet-stream")]
    [InlineData("notes.pdf", "not a media type", "application/pdf")]
    public async Task The_content_type_comes_from_the_file_name_not_from_the_sender(string fileName, string claimed, string stored)
    {
        using var db = _database.NewContext();
        var result = await DocumentEndpoints.UploadDocumentAsync(
            _user, TestHttp.NewContext(), TestHttp.File(fileName, "body", claimed), "Title", "Contract",
            db, _storage, _bus, _audit, NullLoggerFactory.Instance);
        (await TestHttp.ExecuteAsync(result)).StatusCode.Should().Be(200);

        using var check = _database.NewContext();
        (await check.DocumentVersions.SingleAsync()).MIMEType.Should().Be(stored);
    }

    [Fact]
    public async Task A_download_is_labelled_by_its_name_even_when_the_stored_type_is_wrong()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();
        using (var db = _database.NewContext())
        {
            // As a row saved before uploads were checked may look.
            var version = await db.DocumentVersions.SingleAsync();
            version.MIMEType = "text/html";
            await db.SaveChangesAsync();
        }

        var context = TestHttp.NewContext();
        using var downloading = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await DocumentEndpoints.DownloadCurrentVersionAsync(
            documentId, _user, context, downloading, _storage, _audit, NullLoggerFactory.Instance));

        response.ContentType.Should().Be("application/pdf");
        response.ContentDisposition.Should().StartWith("attachment").And.Contain("contract.pdf");
        context.Response.Headers.XContentTypeOptions.ToString().Should().Be("nosniff");
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused_before_anything_is_stored()
    {
        var tooLarge = new FormFile(Stream.Null, 0, UploadRules.MaxFileBytes + 1, "file", "scan.pdf") { Headers = new HeaderDictionary() };

        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await DocumentEndpoints.UploadDocumentAsync(
            _user, TestHttp.NewContext(), tooLarge, "Scan", "Evidence", db, _storage, _bus, _audit, NullLoggerFactory.Instance));

        response.StatusCode.Should().Be(413);
        response.Json.GetProperty("detail").GetString().Should().Contain("25 MB");
        _storage.Blobs.Should().BeEmpty();
        _bus.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task A_new_version_over_the_limit_is_refused_too()
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();
        var tooLarge = new FormFile(Stream.Null, 0, UploadRules.MaxFileBytes + 1, "file", "scan.pdf") { Headers = new HeaderDictionary() };

        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await DocumentEndpoints.UploadNewVersionAsync(
            documentId, _user, TestHttp.NewContext(), tooLarge, "bigger", db, _storage, _bus, _audit, NullLoggerFactory.Instance));

        response.StatusCode.Should().Be(413);
        _storage.Blobs.Should().HaveCount(1);
    }

    [Fact]
    public async Task An_upload_while_storage_is_unreachable_answers_503_and_records_nothing()
    {
        _storage.Unreachable = true;

        var response = await UploadAsync();

        response.StatusCode.Should().Be(503, response.Body);
        response.Json.GetProperty("detail").GetString().Should().Contain("try again");
        using var db = _database.NewContext();
        (await db.Documents.CountAsync()).Should().Be(0);
        _bus.Published.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, 503)]
    [InlineData(false, 404)]
    public async Task A_download_that_cannot_be_read_says_why_and_is_not_recorded_as_a_download(bool unreachable, int expected)
    {
        var documentId = (await UploadAsync()).Json.GetProperty("documentId").GetGuid();
        if (unreachable)
        {
            _storage.Unreachable = true;
        }
        else
        {
            _storage.Blobs.Clear();
        }

        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await DocumentEndpoints.DownloadCurrentVersionAsync(
            documentId, _user, TestHttp.NewContext(), db, _storage, _audit, NullLoggerFactory.Instance));

        response.StatusCode.Should().Be(expected, response.Body);
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().NotContain(e => e.Action == "Download");
    }

    [Fact]
    public void Version_numbers_are_unique_per_document()
    {
        using var db = _database.NewContext();

        db.Model.FindEntityType(typeof(DocumentVersion))!.GetIndexes()
            .Should().Contain(i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(
                new[] { nameof(DocumentVersion.DocumentId), nameof(DocumentVersion.VersionNumber) }));
    }

    [Fact]
    public void AddVersion_numbers_from_the_highest_existing_version_and_keeps_a_single_current()
    {
        var document = new Document(Guid.NewGuid(), TenantA, "t", "c", Guid.NewGuid());
        var first = document.AddVersion(Guid.NewGuid(), "p1", "f", 1, "text/plain", "h", Guid.NewGuid(), "first");
        var second = document.AddVersion(Guid.NewGuid(), "p2", "f", 1, "text/plain", "h", Guid.NewGuid(), "second");

        first.VersionNumber.Should().Be(1);
        second.VersionNumber.Should().Be(2);
        document.Versions.Where(v => v.IsCurrent).Should().ContainSingle().Which.Should().BeSameAs(second);
        document.CurrentVersion.Should().BeSameAs(second);
    }
}
