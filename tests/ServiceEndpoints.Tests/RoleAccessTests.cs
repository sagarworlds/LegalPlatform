using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>
/// Who may call what, endpoint by endpoint, for every role: checked against the policies the real service hosts attach to
/// their routes, so an endpoint added without a rule, or given the wrong one, fails here. Which records a permitted
/// caller then sees is covered with each service's handlers.
/// </summary>
public sealed class RoleAccessTests : IClassFixture<ServiceHostFixture>
{
    // Spelled out here rather than read from RecordAccess, so that a change to the rules themselves also shows up.
    private static readonly string[] Admins = [Roles.SystemAdmin, Roles.OrganizationAdmin];
    private static readonly string[] Staff = [.. Admins, Roles.Attorney, Roles.Paralegal];
    private static readonly string[] StaffAndCompliance = [.. Staff, Roles.ComplianceOfficer];
    private static readonly string[] StaffAndClients = [.. Staff, Roles.Client];
    private static readonly string[] StaffComplianceAndClients = [.. StaffAndCompliance, Roles.Client];
    private static readonly string[] Everyone = [.. Roles.All];

    private static readonly (string Service, string Method, string Route, string[] Allowed)[] Rules =
    [
        ("Case", "POST", "/api/v1/cases", Staff),
        ("Case", "GET", "/api/v1/cases", StaffComplianceAndClients),
        ("Case", "GET", "/api/v1/cases/{id:guid}", StaffComplianceAndClients),
        ("Case", "POST", "/api/v1/cases/{id:guid}/notes", Staff),
        ("Document", "GET", "/api/v1/documents", StaffComplianceAndClients),
        ("Document", "POST", "/api/v1/documents", StaffAndClients),
        ("Document", "POST", "/api/v1/documents/{id:guid}/versions", StaffAndClients),
        ("Document", "GET", "/api/v1/documents/{id:guid}/versions", StaffComplianceAndClients),
        ("Document", "GET", "/api/v1/documents/{id:guid}/download", StaffComplianceAndClients),
        ("Document", "GET", "/api/v1/documents/{id:guid}/versions/{versionId:guid}/download", StaffComplianceAndClients),
        ("Document", "GET", "/api/v1/documents/{id:guid}/metadata", StaffComplianceAndClients),
        ("Workflow", "POST", "/api/v1/workflows/templates", Admins),
        ("Workflow", "GET", "/api/v1/workflows/templates", StaffAndCompliance),
        ("Workflow", "GET", "/api/v1/workflows/instances", StaffAndCompliance),
        ("Workflow", "POST", "/api/v1/workflows/instances", Staff),
        ("Workflow", "GET", "/api/v1/workflows/instances/{id:guid}", StaffAndCompliance),
        // A compliance officer may decide a step assigned to them; the handler refuses them every other step.
        ("Workflow", "POST", "/api/v1/workflows/instances/{id:guid}/approve", StaffAndCompliance),
        ("Workflow", "POST", "/api/v1/workflows/instances/{id:guid}/reject", StaffAndCompliance),
        ("Notification", "GET", "/api/v1/notifications", Everyone),
        ("Notification", "GET", "/api/v1/notifications/unread-count", Everyone),
        ("Notification", "POST", "/api/v1/notifications/{id:guid}/read", Everyone),
        ("Reporting", "GET", "/api/v1/reports/dashboard", StaffAndCompliance),
        ("Search", "GET", "/api/v1/search", StaffComplianceAndClients),
    ];

    private readonly ServiceHostFixture _hosts;

    public RoleAccessTests(ServiceHostFixture hosts)
    {
        _hosts = hosts;
    }

    public static TheoryData<string, string, string, string[]> EveryRule
    {
        get
        {
            var data = new TheoryData<string, string, string, string[]>();
            foreach (var rule in Rules)
            {
                data.Add(rule.Service, rule.Method, rule.Route, rule.Allowed);
            }

            return data;
        }
    }

    private static IEnumerable<(string Method, string Route, RouteEndpoint Endpoint)> ApiEndpoints(RunningService running) =>
        from endpoint in running.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        let route = endpoint.RoutePattern.RawText!.TrimEnd('/')
        where route.StartsWith("/api/", StringComparison.Ordinal)
        from method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods
        select (method, route, endpoint);

    [Theory]
    [InlineData("Case")]
    [InlineData("Document")]
    [InlineData("Workflow")]
    [InlineData("Notification")]
    [InlineData("Reporting")]
    [InlineData("Search")]
    public async Task No_endpoint_is_left_without_a_rule(string service)
    {
        var mapped = ApiEndpoints(await _hosts.GetAsync(service)).Select(e => $"{e.Method} {e.Route}");

        mapped.Should().BeEquivalentTo(Rules.Where(r => r.Service == service).Select(r => $"{r.Method} {r.Route}"));
    }

    [Theory]
    [MemberData(nameof(EveryRule))]
    public async Task Each_endpoint_admits_exactly_the_roles_the_rules_give_it(string service, string method, string route, string[] allowed)
    {
        var running = await _hosts.GetAsync(service);
        var endpoint = ApiEndpoints(running).Single(e => e.Method == method && e.Route == route).Endpoint;
        using var scope = running.Services.CreateScope();
        var policy = await AuthorizationPolicy.CombineAsync(
            scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>(),
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();

        var admitted = new List<string>();
        foreach (var role in Roles.All)
        {
            var caller = TestUsers.ToPrincipal(TestUsers.Create(Guid.NewGuid(), role));
            if ((await authorization.AuthorizeAsync(caller, resource: null, policy!)).Succeeded)
            {
                admitted.Add(role);
            }
        }

        admitted.Should().BeEquivalentTo(allowed, "of {0} {1}", method, route);
    }

    /// <summary>The same rules through the real request pipeline, with real tokens. Refusals never reach a database.</summary>
    [Theory]
    [MemberData(nameof(EveryRule))]
    public async Task A_role_the_rules_leave_out_is_answered_with_403(string service, string method, string route, string[] allowed)
    {
        var running = await _hosts.GetAsync(service);
        var settings = running.Services.GetRequiredService<JwtSettings>();
        var path = Regex.Replace(route, @"\{[^}]+\}", Guid.NewGuid().ToString());

        foreach (var role in Roles.All.Except(allowed))
        {
            var token = ServiceWiringTests.Token(settings, Guid.NewGuid(), role);

            var status = await ServiceWiringTests.SendAsync(running.Client, new HttpMethod(method), path, token);

            status.Should().Be(HttpStatusCode.Forbidden, "{0} may not {1} {2}", role, method, route);
        }
    }
}
