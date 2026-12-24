using Auditing;
using Contracts;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using WorkflowService.Endpoints;
using WorkflowService.Infrastructure;
using Xunit;

namespace ServiceEndpoints.Tests;

public class WorkflowEndpointsTests : IDisposable
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();

    private readonly FakeEventBus _bus = new();
    private readonly SqliteDatabase<WorkflowDbContext> _database;
    private readonly IAuditPublisher _audit;

    private readonly UserContext _admin = TestUsers.Create(TenantA, Roles.OrganizationAdmin);
    private readonly UserContext _attorney = TestUsers.Create(TenantA, Roles.Attorney);
    private readonly UserContext _paralegal = TestUsers.Create(TenantA, Roles.Paralegal);

    public WorkflowEndpointsTests()
    {
        _database = new SqliteDatabase<WorkflowDbContext>(_bus);
        _audit = TestAudit.For(_bus, "WorkflowService");
    }

    public void Dispose()
    {
        _database.Dispose();
        _bus.AssertNothingLeftUnsaved();
    }

    private async Task<HttpResponseSnapshot> CreateTemplateAsync(UserContext user, params (string Name, string Role)[] steps)
    {
        using var db = _database.NewContext();
        var request = new WorkflowEndpoints.CreateTemplateRequest(
            "Contract review", "desc",
            steps.Select(s => new WorkflowEndpoints.StepDefinitionRequest(s.Name, s.Role, 3, true)).ToList());
        return await TestHttp.ExecuteAsync(await WorkflowEndpoints.CreateTemplateAsync(request, user, TestHttp.NewContext(), db, _audit));
    }

    private async Task<Guid> CreateTwoStepTemplateAsync(UserContext? creator = null)
    {
        var response = await CreateTemplateAsync(creator ?? _admin, ("Attorney review", Roles.Attorney), ("Paralegal filing", Roles.Paralegal));
        response.StatusCode.Should().Be(201, response.Body);
        return response.Json.GetProperty("id").GetGuid();
    }

    private async Task<HttpResponseSnapshot> StartAsync(UserContext user, Guid templateId)
    {
        using var db = _database.NewContext();
        var result = await WorkflowEndpoints.StartWorkflowInstanceAsync(
            new WorkflowEndpoints.StartWorkflowRequest(templateId, "Case", Guid.NewGuid()), user, TestHttp.NewContext(), db, _bus, _audit);
        return await TestHttp.ExecuteAsync(result);
    }

    private Task<IResult> ApproveOnAsync(WorkflowDbContext db, UserContext user, Guid instanceId) =>
        WorkflowEndpoints.ApproveStepAsync(
            instanceId, new WorkflowEndpoints.StepActionRequest("ok"), user, TestHttp.NewContext(), db, _bus, _audit, NullLoggerFactory.Instance);

    private Task<IResult> RejectOnAsync(WorkflowDbContext db, UserContext user, Guid instanceId) =>
        WorkflowEndpoints.RejectWorkflowAsync(
            instanceId, new WorkflowEndpoints.StepActionRequest("not acceptable"), user, TestHttp.NewContext(), db, _bus, _audit, NullLoggerFactory.Instance);

    private async Task<HttpResponseSnapshot> ApproveAsync(UserContext user, Guid instanceId)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await ApproveOnAsync(db, user, instanceId));
    }

    private async Task<HttpResponseSnapshot> RejectAsync(UserContext user, Guid instanceId)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await RejectOnAsync(db, user, instanceId));
    }

    /// <summary>
    /// Runs <paramref name="late"/> on a context that read the workflow before <paramref name="early"/> saved its decision,
    /// which is what happens when two people decide at the same moment.
    /// </summary>
    private async Task<(HttpResponseSnapshot Early, HttpResponseSnapshot Late)> DecideAtOnceAsync(
        Guid instanceId,
        Func<Task<HttpResponseSnapshot>> early,
        Func<WorkflowDbContext, Task<IResult>> late)
    {
        using var stale = _database.NewContext();
        await stale.Instances
            .Include(i => i.WorkflowTemplate).ThenInclude(t => t.Steps)
            .SingleAsync(i => i.Id == instanceId);

        var first = await early();
        // Creating a context re-points the fake bus; point it back at the request that is about to save.
        _bus.AttachTo(stale);
        return (first, await TestHttp.ExecuteAsync(await late(stale)));
    }

    private IReadOnlyList<AuditLogCreatedIntegrationEvent> AuditRecords(string action) =>
        _bus.Of<AuditLogCreatedIntegrationEvent>().Where(e => e.Action == action).ToList();

    [Fact]
    public async Task Creating_a_template_returns_a_serializable_201()
    {
        var response = await CreateTemplateAsync(_admin, ("Attorney review", Roles.Attorney));

        response.StatusCode.Should().Be(201);
        response.Json.GetProperty("steps").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task A_step_assigned_to_a_role_that_does_not_exist_is_rejected()
    {
        var response = await CreateTemplateAsync(_admin, ("Impossible step", "Wizard"));

        response.StatusCode.Should().Be(400);
        response.Body.Should().Contain("Wizard");
    }

    [Theory]
    [InlineData(Roles.Client)]
    [InlineData(Roles.SecurityAuditor)]
    [InlineData(Roles.User)]
    public async Task A_step_cannot_be_given_to_a_role_that_has_no_access_to_workflows(string role)
    {
        var response = await CreateTemplateAsync(_admin, ("Unreachable step", role));

        response.StatusCode.Should().Be(400);
        response.Body.Should().Contain(role);
    }

    [Fact]
    public async Task A_compliance_officer_decides_the_step_assigned_to_them_and_no_other()
    {
        var compliance = TestUsers.Create(TenantA, Roles.ComplianceOfficer);
        var template = await CreateTemplateAsync(_admin, ("Compliance check", Roles.ComplianceOfficer), ("Sign-off", Roles.Attorney));
        var instanceId = (await StartAsync(_attorney, template.Json.GetProperty("id").GetGuid())).Json.GetProperty("id").GetGuid();

        (await ApproveAsync(compliance, instanceId)).StatusCode.Should().Be(200);
        (await ApproveAsync(compliance, instanceId)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task A_template_without_steps_is_rejected()
    {
        (await CreateTemplateAsync(_admin)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Templates_are_only_listed_for_their_own_tenant()
    {
        await CreateTwoStepTemplateAsync();

        using var db = _database.NewContext();
        var own = await TestHttp.ExecuteAsync(await WorkflowEndpoints.GetTemplatesAsync(_admin, db));
        var other = await TestHttp.ExecuteAsync(await WorkflowEndpoints.GetTemplatesAsync(TestUsers.Create(TenantB, Roles.OrganizationAdmin), db));

        own.Json.GetArrayLength().Should().Be(1);
        other.Json.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task A_workflow_cannot_be_started_from_another_tenants_template()
    {
        var templateId = await CreateTwoStepTemplateAsync();

        var response = await StartAsync(TestUsers.Create(TenantB, Roles.Attorney), templateId);

        response.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Starting_a_workflow_returns_a_serializable_201_and_announces_the_first_step()
    {
        var templateId = await CreateTwoStepTemplateAsync();

        var response = await StartAsync(_attorney, templateId);

        response.StatusCode.Should().Be(201, response.Body);
        response.Json.GetProperty("status").GetString().Should().Be("Pending");
        response.Json.GetProperty("history").GetArrayLength().Should().Be(1);
        _bus.Of<WorkflowStepAssignedIntegrationEvent>().Should().ContainSingle(e => e.AssignedRole == Roles.Attorney);
    }

    private async Task<HttpResponseSnapshot> ListAsync(UserContext user, string? status = null, bool? mine = null, int? from = null, int? size = null)
    {
        using var db = _database.NewContext();
        return await TestHttp.ExecuteAsync(await WorkflowEndpoints.ListWorkflowInstancesAsync(status, mine, from, size, user, db));
    }

    [Fact]
    public async Task The_list_shows_where_each_workflow_is_waiting_and_whether_the_caller_can_act()
    {
        var templateId = await CreateTwoStepTemplateAsync();
        await StartAsync(_attorney, templateId);

        var asAttorney = (await ListAsync(_attorney)).Json.EnumerateArray().Single();
        asAttorney.GetProperty("templateName").GetString().Should().Be("Contract review");
        asAttorney.GetProperty("status").GetString().Should().Be("Pending");
        asAttorney.GetProperty("currentStepName").GetString().Should().Be("Attorney review");
        asAttorney.GetProperty("currentStepRole").GetString().Should().Be(Roles.Attorney);
        asAttorney.GetProperty("canAction").GetBoolean().Should().BeTrue();
        asAttorney.GetProperty("startedAt").ValueKind.Should().NotBe(System.Text.Json.JsonValueKind.Null);

        (await ListAsync(_paralegal)).Json.EnumerateArray().Single().GetProperty("canAction").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task The_my_tasks_filter_returns_only_pending_workflows_waiting_on_a_role_the_caller_holds()
    {
        var templateId = await CreateTwoStepTemplateAsync();
        var instanceId = (await StartAsync(_attorney, templateId)).Json.GetProperty("id").GetGuid();

        (await ListAsync(_attorney, mine: true)).Json.GetArrayLength().Should().Be(1);
        (await ListAsync(_paralegal, mine: true)).Json.GetArrayLength().Should().Be(0, "step 1 is for attorneys");

        await ApproveAsync(_attorney, instanceId);

        (await ListAsync(_attorney, mine: true)).Json.GetArrayLength().Should().Be(0, "step 2 is for paralegals now");
        (await ListAsync(_paralegal, mine: true)).Json.GetArrayLength().Should().Be(1);

        await ApproveAsync(_paralegal, instanceId);

        (await ListAsync(_paralegal, mine: true)).Json.GetArrayLength().Should().Be(0, "a completed workflow is nobody's task");
        (await ListAsync(_paralegal, status: "Approved")).Json.GetArrayLength().Should().Be(1);
        (await ListAsync(_paralegal, status: "Pending")).Json.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task The_list_never_shows_another_tenants_workflows_and_is_paged()
    {
        var templateId = await CreateTwoStepTemplateAsync();
        await StartAsync(_attorney, templateId);
        await StartAsync(_attorney, templateId);
        await StartAsync(_attorney, templateId);

        (await ListAsync(TestUsers.Create(TenantB, Roles.Attorney))).Json.GetArrayLength().Should().Be(0);
        (await ListAsync(_attorney, size: 2)).Json.GetArrayLength().Should().Be(2);
        (await ListAsync(_attorney, from: 2, size: 2)).Json.GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Instance_details_are_serializable()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();

        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await WorkflowEndpoints.GetWorkflowInstanceDetailsAsync(instanceId, _attorney, db));

        response.StatusCode.Should().Be(200);
        response.Json.GetProperty("steps").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task A_user_without_the_steps_role_cannot_approve_it()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();

        var response = await ApproveAsync(_paralegal, instanceId);

        response.StatusCode.Should().Be(403);
        _bus.Published.OfType<WorkflowCompletedIntegrationEvent>().Should().BeEmpty();

        using var db = _database.NewContext();
        var instance = await db.Instances.Include(i => i.HistoryEntries).SingleAsync();
        instance.CurrentStepOrder.Should().Be(1);
        instance.HistoryEntries.Should().HaveCount(1, "a refused approval must leave no trace in the history");
    }

    [Fact]
    public async Task Approving_every_step_in_turn_completes_the_workflow()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();

        var first = await ApproveAsync(_attorney, instanceId);
        first.StatusCode.Should().Be(200, first.Body);
        first.Json.GetProperty("currentStepOrder").GetInt32().Should().Be(2);
        _bus.Of<WorkflowStepAssignedIntegrationEvent>().Should().Contain(e => e.AssignedRole == Roles.Paralegal);

        var second = await ApproveAsync(_paralegal, instanceId);
        second.StatusCode.Should().Be(200, second.Body);
        second.Json.GetProperty("status").GetString().Should().Be("Approved");
        _bus.Of<WorkflowCompletedIntegrationEvent>().Should().ContainSingle(e => e.Status == "Approved");

        using var db = _database.NewContext();
        (await db.History.CountAsync()).Should().Be(3, "start + two approvals");
    }

    [Fact]
    public async Task The_wrong_role_cannot_approve_the_second_step_either()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();
        await ApproveAsync(_attorney, instanceId);

        (await ApproveAsync(_attorney, instanceId)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Rejecting_persists_the_rejection_and_announces_it()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();

        var response = await RejectAsync(_attorney, instanceId);

        response.StatusCode.Should().Be(200, response.Body);
        response.Json.GetProperty("status").GetString().Should().Be("Rejected");

        _bus.Of<WorkflowCompletedIntegrationEvent>().Should().ContainSingle(e => e.Status == "Rejected");
        using var verify = _database.NewContext();
        (await verify.History.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task A_completed_workflow_cannot_be_approved_again()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();
        await ApproveAsync(_attorney, instanceId);
        await ApproveAsync(_paralegal, instanceId);

        (await ApproveAsync(_paralegal, instanceId)).StatusCode.Should().Be(400);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approving_and_rejecting_at_the_same_moment_lets_only_the_first_through(bool rejectFirst)
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();
        var secondAttorney = TestUsers.Create(TenantA, Roles.Attorney);

        var (early, late) = await DecideAtOnceAsync(
            instanceId,
            () => rejectFirst ? RejectAsync(_attorney, instanceId) : ApproveAsync(_attorney, instanceId),
            db => rejectFirst ? ApproveOnAsync(db, secondAttorney, instanceId) : RejectOnAsync(db, secondAttorney, instanceId));

        early.StatusCode.Should().Be(200, early.Body);
        late.StatusCode.Should().Be(409, late.Body);

        using var verify = _database.NewContext();
        var instance = await verify.Instances.Include(i => i.HistoryEntries).SingleAsync();
        instance.Status.Should().Be(rejectFirst ? "Rejected" : "Pending");
        instance.HistoryEntries.Select(h => h.Action).Should().BeEquivalentTo("Start", rejectFirst ? "Reject" : "Approve");

        // The refused decision must leave nothing behind: no event for other services and no audit record.
        AuditRecords(rejectFirst ? "Approve" : "Reject").Should().BeEmpty();
        _bus.Of<WorkflowCompletedIntegrationEvent>().Should().HaveCount(rejectFirst ? 1 : 0);
    }

    [Fact]
    public async Task Two_approvals_of_the_same_step_advance_the_workflow_once()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();

        var (early, late) = await DecideAtOnceAsync(
            instanceId,
            () => ApproveAsync(_attorney, instanceId),
            db => ApproveOnAsync(db, TestUsers.Create(TenantA, Roles.Attorney), instanceId));

        early.StatusCode.Should().Be(200, early.Body);
        late.StatusCode.Should().Be(409, late.Body);
        _bus.Of<WorkflowStepAssignedIntegrationEvent>().Where(e => e.AssignedRole == Roles.Paralegal).Should().ContainSingle();
        AuditRecords("Approve").Should().ContainSingle();

        // The step after it is unaffected: the next approver can carry on.
        (await ApproveAsync(_paralegal, instanceId)).StatusCode.Should().Be(200);
    }

    [Fact]
    public async Task Creating_starting_and_approving_are_recorded_in_the_audit_log()
    {
        var templateId = await CreateTwoStepTemplateAsync();
        var instanceId = (await StartAsync(_attorney, templateId)).Json.GetProperty("id").GetGuid();
        await ApproveAsync(_attorney, instanceId);

        var created = AuditRecords("Create").Should().ContainSingle().Subject;
        created.EntityType.Should().Be("WorkflowTemplate");
        created.EntityId.Should().Be(templateId.ToString());
        created.UserId.Should().Be(_admin.UserId);
        created.TenantId.Should().Be(TenantA);

        AuditRecords("Start").Should().ContainSingle(e => e.EntityId == instanceId.ToString() && e.UserId == _attorney.UserId);

        var approval = AuditRecords("Approve").Should().ContainSingle().Subject;
        approval.ServiceName.Should().Be("WorkflowService");
        approval.EntityType.Should().Be("WorkflowInstance");
        approval.EntityId.Should().Be(instanceId.ToString());
        approval.UserId.Should().Be(_attorney.UserId);
        approval.OldValues.Should().Be("StepOrder: 1, Status: Pending");
        approval.NewValues.Should().Be("StepOrder: 2, Status: Pending");
    }

    [Fact]
    public async Task A_rejection_is_recorded_in_the_audit_log()
    {
        var instanceId = (await StartAsync(_attorney, await CreateTwoStepTemplateAsync())).Json.GetProperty("id").GetGuid();
        await RejectAsync(_attorney, instanceId);

        AuditRecords("Reject").Should().ContainSingle(e =>
            e.EntityId == instanceId.ToString() && e.UserId == _attorney.UserId && e.NewValues == "StepOrder: 1, Status: Rejected");
    }
}
