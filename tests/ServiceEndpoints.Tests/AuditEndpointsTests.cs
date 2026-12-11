using AuditService.Domain;
using Auditing;
using AuditService.Endpoints;
using AuditService.Infrastructure;
using Contracts;
using FluentAssertions;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

public class AuditEndpointsTests : IDisposable
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();

    private readonly SqliteDatabase<AuditDbContext> _database;
    private readonly FakeEventBus _bus = new();
    private readonly IAuditPublisher _audit;

    public AuditEndpointsTests()
    {
        _audit = TestAudit.For(_bus, "AuditService");
        _database = new SqliteDatabase<AuditDbContext>(_bus);

        // Failed logins and registrations are recorded with no tenant (Guid.Empty): they must not leak to tenant-scoped readers.
        using var db = _database.NewContext();
        db.AuditLogs.AddRange(
            Log(TenantA, "Create"), Log(TenantA, "Login"), Log(TenantB, "Create"), Log(Guid.Empty, "Login"));
        db.SaveChanges();
    }

    public void Dispose()
    {
        _database.Dispose();
        _bus.AssertNothingLeftUnsaved();
    }

    private static AuditLog Log(Guid tenantId, string action) =>
        new(Guid.NewGuid(), tenantId, Guid.NewGuid(), "TestService", "Case", "1", action, "", "", "127.0.0.1", "ua", "c", "t", "Success", "hash");

    private async Task<HttpResponseSnapshot> QueryAsync(UserContext user, string? action = null)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await AuditEndpoints.QueryAuditLogsAsync(user, db, action, null, null, null));
    }

    [Fact]
    public async Task A_system_administrator_sees_every_tenants_logs_including_tenantless_ones()
    {
        var response = await QueryAsync(TestUsers.Create(TenantA, Roles.SystemAdmin));

        response.Json.GetArrayLength().Should().Be(4);
    }

    [Theory]
    [InlineData(Roles.ComplianceOfficer)]
    [InlineData(Roles.SecurityAuditor)]
    [InlineData(Roles.OrganizationAdmin)]
    public async Task Other_audit_readers_only_see_their_own_tenant(string role)
    {
        var response = await QueryAsync(TestUsers.Create(TenantA, role));

        response.Json.GetArrayLength().Should().Be(2);
        response.Json.EnumerateArray().Select(l => l.GetProperty("tenantId").GetGuid()).Should().OnlyContain(t => t == TenantA);
    }

    [Fact]
    public async Task Filters_apply_within_the_callers_scope()
    {
        var response = await QueryAsync(TestUsers.Create(TenantA, Roles.ComplianceOfficer), action: "Login");

        response.Json.GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task A_reader_without_a_tenant_is_refused_instead_of_being_shown_the_tenantless_logs()
    {
        var response = await QueryAsync(TestUsers.Create(tenantId: null, Roles.ComplianceOfficer));

        response.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Exporting_is_tenant_scoped_and_is_itself_audited()
    {
        var user = TestUsers.Create(TenantA, Roles.ComplianceOfficer);

        using var db = _database.NewContext();
        var result = await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest("csv", null, null, null, null), user, TestHttp.NewContext(), db, _audit);
        var response = await TestHttp.ExecuteAsync(result);

        response.StatusCode.Should().Be(200);
        response.ContentType.Should().StartWith("text/csv");
        response.ContentDisposition.Should().Contain("attachment").And.Contain("audit-export-").And.Contain(".csv");
        CsvLines(response.Body).Should().HaveCount(3, "a header and the two records of the caller's tenant");
        _bus.Of<AuditLogCreatedIntegrationEvent>().Should().ContainSingle(e => e.Action == "Export" && e.TenantId == TenantA);
    }

    private static string[] CsvLines(string csv) => csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public async Task The_export_is_real_csv_with_a_header_and_every_record_field()
    {
        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest("CSV", "Create", null, null, null),
            TestUsers.Create(TenantA, Roles.ComplianceOfficer), TestHttp.NewContext(), db, _audit));

        var lines = CsvLines(response.Body);
        lines[0].Should().Be("Timestamp,TenantId,UserId,ServiceName,EntityType,EntityId,Action,Outcome,OldValues,NewValues,IPAddress,UserAgent,CorrelationId,TraceId,Hash");
        lines.Should().HaveCount(2, "the Create filter leaves one record");
        lines[1].Should().Contain(TenantA.ToString()).And.Contain(",Create,Success,");
    }

    [Theory]
    [InlineData("pdf")]
    [InlineData("")]
    [InlineData("xlsx")]
    public async Task An_unsupported_export_format_is_refused_instead_of_returning_a_fake_file(string format)
    {
        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest(format, null, null, null, null),
            TestUsers.Create(TenantA, Roles.ComplianceOfficer), TestHttp.NewContext(), db, _audit));

        response.StatusCode.Should().Be(400);
        response.Body.Should().Contain("csv");
        _bus.Published.Should().BeEmpty("a refused export is not an export");
    }

    [Fact]
    public async Task An_export_larger_than_the_cap_is_refused_with_advice_to_narrow_the_filters()
    {
        using (var db = _database.NewContext())
        {
            db.AuditLogs.AddRange(Enumerable.Range(0, AuditEndpoints.MaxExportRows + 1)
                .Select(i => new AuditLog(Guid.NewGuid(), TenantB, Guid.NewGuid(), "Svc", "Case", i.ToString(), "Bulk", "", "", "ip", "ua", "c", "t", "Success", "h")));
            db.SaveChanges();
        }

        using var scope = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest("csv", "Bulk", null, null, null),
            TestUsers.Create(TenantB, Roles.ComplianceOfficer), TestHttp.NewContext(), scope, _audit));

        response.StatusCode.Should().Be(400);
        response.Body.Should().Contain("Narrow the filters");
        _bus.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Queries_are_paged_and_bounded()
    {
        using (var db = _database.NewContext())
        {
            db.AuditLogs.AddRange(Enumerable.Range(0, 30)
                .Select(i => new AuditLog(Guid.NewGuid(), TenantB, Guid.NewGuid(), "Svc", "Case", i.ToString(), "Page", "", "", "ip", "ua", "c", "t", "Success", "h")));
            db.SaveChanges();
        }
        var reader = TestUsers.Create(TenantB, Roles.ComplianceOfficer);

        async Task<int> CountAsync(int? from, int? size)
        {
            using var db = _database.NewContext();
            var response = await TestHttp.ExecuteAsync(await AuditEndpoints.QueryAuditLogsAsync(reader, db, "Page", null, null, null, from, size));
            return response.Json.GetArrayLength();
        }

        (await CountAsync(null, null)).Should().Be(30, "the default page is large enough for all 30");
        (await CountAsync(0, 10)).Should().Be(10);
        (await CountAsync(25, 10)).Should().Be(5, "the last, partial page");
        (await CountAsync(0, 100_000)).Should().Be(30, "an oversized request is clamped to the maximum, not honoured");
    }

    [Fact]
    public async Task Exporting_without_a_tenant_is_refused_and_not_audited_as_a_success()
    {
        using var db = _database.NewContext();
        var result = await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest("csv", null, null, null, null),
            TestUsers.Create(tenantId: null, Roles.ComplianceOfficer), TestHttp.NewContext(), db, _audit);

        (await TestHttp.ExecuteAsync(result)).StatusCode.Should().Be(403);
        _bus.Published.Should().BeEmpty();
    }
}
