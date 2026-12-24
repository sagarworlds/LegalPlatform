using Auditing;
using CaseService.Endpoints;
using CaseService.Infrastructure;
using Contracts;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ServiceDefaults.Paging;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

public class CaseEndpointsTests : IDisposable
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();

    private readonly SqliteDatabase<CaseDbContext> _database;
    private readonly FakeEventBus _bus = new();
    private readonly IAuditPublisher _audit;

    public CaseEndpointsTests()
    {
        _audit = TestAudit.For(_bus, "CaseService");
        _database = new SqliteDatabase<CaseDbContext>(_bus);
    }

    public void Dispose()
    {
        _database.Dispose();
        _bus.AssertNothingLeftUnsaved();
    }

    private async Task<HttpResponseSnapshot> CreateAsync(Guid tenant, string caseNumber, Guid? clientId = null)
    {
        using var db = _database.NewContext();
        var result = await CaseEndpoints.CreateCaseAsync(
            new CaseEndpoints.CreateCaseRequest("Title", "Description", caseNumber, clientId ?? Guid.NewGuid(), Guid.NewGuid(), null),
            TestUsers.Create(tenant, Roles.Attorney), TestHttp.NewContext(), db, _bus, _audit);
        return await TestHttp.ExecuteAsync(result);
    }

    private Task<HttpResponseSnapshot> GetDetailAsync(Guid tenant, Guid id) =>
        GetDetailAsync(TestUsers.Create(tenant, Roles.Attorney), id);

    private async Task<HttpResponseSnapshot> GetDetailAsync(UserContext user, Guid id)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await CaseEndpoints.GetCaseDetailsAsync(id, user, db));
    }

    private async Task<IEnumerable<string?>> ListedNumbersAsync(UserContext user, int? from = null, int? size = null)
    {
        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await CaseEndpoints.ListCasesAsync(from, size, user, db));
        return response.Json.EnumerateArray().Select(c => c.GetProperty("caseNumber").GetString()).ToList();
    }

    [Fact]
    public async Task Create_returns_a_serializable_201_with_the_initial_timeline_entry()
    {
        var response = await CreateAsync(TenantA, "CASE-1");

        response.StatusCode.Should().Be(201);
        response.Json.GetProperty("caseNumber").GetString().Should().Be("CASE-1");
        response.Json.GetProperty("timelineEntries").GetArrayLength().Should().Be(1);
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().ContainSingle(e => e.Action == "Create");
    }

    [Fact]
    public async Task Creating_a_case_commits_the_search_event_and_the_audit_event_with_it()
    {
        var response = await CreateAsync(TenantA, "CASE-1");

        var caseId = response.Json.GetProperty("id").GetGuid();
        var created = _bus.Of<CaseCreatedIntegrationEvent>().Should().ContainSingle().Subject;
        created.CaseId.Should().Be(caseId);
        created.TenantId.Should().Be(TenantA);
        created.CaseNumber.Should().Be("CASE-1");
        created.ClientId.Should().NotBeEmpty("search uses it to show the case to its client");
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().ContainSingle(e => e.Action == "Create" && e.EntityId == caseId.ToString());
        _bus.Discarded.Should().BeEmpty();
    }

    [Fact]
    public async Task A_rejected_duplicate_publishes_nothing_more()
    {
        await CreateAsync(TenantA, "CASE-1");
        var publishedBefore = _bus.Published.Count;

        (await CreateAsync(TenantA, "CASE-1")).StatusCode.Should().Be(400);

        _bus.Published.Should().HaveCount(publishedBefore);
    }

    [Fact]
    public async Task Detail_returns_the_case_with_its_timeline_instead_of_failing_on_the_entity_cycle()
    {
        var id = (await CreateAsync(TenantA, "CASE-1")).Json.GetProperty("id").GetGuid();

        var response = await GetDetailAsync(TenantA, id);

        response.StatusCode.Should().Be(200);
        response.Json.GetProperty("timelineEntries").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Adding_a_note_inserts_a_timeline_entry()
    {
        var id = (await CreateAsync(TenantA, "CASE-1")).Json.GetProperty("id").GetGuid();

        using (var db = _database.NewContext())
        {
            var result = await CaseEndpoints.AddTimelineNoteAsync(
                id, new CaseEndpoints.AddNoteRequest("Filed motion"), TestUsers.Create(TenantA, Roles.Attorney), TestHttp.NewContext(), db, _audit);
            var note = await TestHttp.ExecuteAsync(result);

            note.StatusCode.Should().Be(200);
            note.Json.GetProperty("eventDescription").GetString().Should().Be("Filed motion");
        }

        var detail = await GetDetailAsync(TenantA, id);
        detail.Json.GetProperty("timelineEntries").GetArrayLength().Should().Be(2);
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().Contain(e => e.Action == "AddNote");
    }

    [Fact]
    public async Task A_case_number_can_be_reused_by_another_tenant()
    {
        (await CreateAsync(TenantA, "CASE-1")).StatusCode.Should().Be(201);

        var other = await CreateAsync(TenantB, "CASE-1");

        other.StatusCode.Should().Be(201);
    }

    [Fact]
    public async Task A_case_number_cannot_be_reused_within_a_tenant()
    {
        (await CreateAsync(TenantA, "CASE-1")).StatusCode.Should().Be(201);

        var duplicate = await CreateAsync(TenantA, "CASE-1");

        duplicate.StatusCode.Should().Be(400);
    }

    [Theory]
    [InlineData("case-1")]
    [InlineData(" Case-1 ")]
    public async Task A_case_number_that_differs_only_by_letter_case_or_spaces_is_the_same_number(string number)
    {
        (await CreateAsync(TenantA, "CASE-1")).StatusCode.Should().Be(201);

        (await CreateAsync(TenantA, number)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task The_list_comes_in_pages_newest_first()
    {
        foreach (var number in new[] { "OLDEST", "MIDDLE", "NEWEST" })
        {
            await CreateAsync(TenantA, number);
        }

        var user = TestUsers.Create(TenantA, Roles.Attorney);

        (await ListedNumbersAsync(user, size: 2)).Should().Equal("NEWEST", "MIDDLE");
        (await ListedNumbersAsync(user, from: 2, size: 2)).Should().Equal("OLDEST");
    }

    [Fact]
    public async Task A_list_without_a_size_returns_at_most_one_page()
    {
        for (var i = 0; i <= PageRequest.DefaultSize; i++)
        {
            await CreateAsync(TenantA, $"CASE-{i}");
        }

        (await ListedNumbersAsync(TestUsers.Create(TenantA, Roles.Attorney))).Should().HaveCount(PageRequest.DefaultSize);
    }

    [Fact]
    public async Task Another_tenants_case_is_not_found()
    {
        var id = (await CreateAsync(TenantA, "CASE-1")).Json.GetProperty("id").GetGuid();

        (await GetDetailAsync(TenantB, id)).StatusCode.Should().Be(404);

        using var db = _database.NewContext();
        var note = await CaseEndpoints.AddTimelineNoteAsync(
            id, new CaseEndpoints.AddNoteRequest("x"), TestUsers.Create(TenantB, Roles.Attorney), TestHttp.NewContext(), db, _audit);
        (await TestHttp.ExecuteAsync(note)).StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task List_only_returns_the_callers_tenant()
    {
        await CreateAsync(TenantA, "A-1");
        await CreateAsync(TenantB, "B-1");

        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await CaseEndpoints.ListCasesAsync(null, null, TestUsers.Create(TenantA, Roles.Attorney), db));

        response.Json.GetArrayLength().Should().Be(1);
        response.Json[0].GetProperty("caseNumber").GetString().Should().Be("A-1");
    }

    [Fact]
    public async Task A_client_lists_only_the_cases_that_record_them_as_the_client()
    {
        var client = TestUsers.Create(TenantA, Roles.Client);
        await CreateAsync(TenantA, "OWN", client.UserId);
        await CreateAsync(TenantA, "OTHER");

        (await ListedNumbersAsync(client)).Should().Equal("OWN");
    }

    [Fact]
    public async Task A_client_opens_their_case_without_the_firms_notes()
    {
        var client = TestUsers.Create(TenantA, Roles.Client);
        var id = (await CreateAsync(TenantA, "OWN", client.UserId)).Json.GetProperty("id").GetGuid();

        var response = await GetDetailAsync(client, id);

        response.StatusCode.Should().Be(200);
        response.Json.GetProperty("caseNumber").GetString().Should().Be("OWN");
        response.Json.GetProperty("timelineEntries").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Someone_elses_case_is_not_found_for_a_client()
    {
        var id = (await CreateAsync(TenantA, "OTHER")).Json.GetProperty("id").GetGuid();

        (await GetDetailAsync(TestUsers.Create(TenantA, Roles.Client), id)).StatusCode.Should().Be(404);
    }

    [Theory]
    [InlineData(Roles.Paralegal)]
    [InlineData(Roles.ComplianceOfficer)]
    public async Task Staff_and_compliance_officers_see_every_case_with_its_notes(string role)
    {
        var id = (await CreateAsync(TenantA, "CASE-1")).Json.GetProperty("id").GetGuid();
        var user = TestUsers.Create(TenantA, role);

        (await ListedNumbersAsync(user)).Should().Equal("CASE-1");
        (await GetDetailAsync(user, id)).Json.GetProperty("timelineEntries").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Holding_a_staff_role_as_well_as_the_client_role_shows_every_case()
    {
        await CreateAsync(TenantA, "CASE-1");

        (await ListedNumbersAsync(TestUsers.Create(TenantA, Roles.Client, Roles.Attorney))).Should().Equal("CASE-1");
    }

    [Fact]
    public void The_case_number_index_is_scoped_to_the_tenant()
    {
        using var db = _database.NewContext();
        var index = db.Model.FindEntityType(typeof(CaseService.Domain.Case))!
            .GetIndexes().Single(i => i.IsUnique);

        index.Properties.Select(p => p.Name).Should().Equal(nameof(CaseService.Domain.Case.TenantId), nameof(CaseService.Domain.Case.NormalizedCaseNumber));
    }
}
