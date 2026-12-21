using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntegrationTests;

/// <summary>
/// Starts one real HTTP upstream per service, tells the gateway where they are the way .NET Aspire does
/// (<c>services__{resource}__http__0</c>), and exposes a gateway client. The gateway's cluster addresses are the Aspire
/// resource names (<c>http://identityservice</c>), so a request only reaches an upstream if service discovery is wired into
/// YARP; a route that merely matches (the check <see cref="GatewayRoutingTests"/> makes) says nothing about that.
/// </summary>
public sealed class GatewayWithUpstreamsFixture : IAsyncLifetime
{
    /// <summary>The Aspire resource names in <c>src/AppHost/Program.cs</c>, which the gateway's clusters point at.</summary>
    public static readonly string[] ServiceNames =
    [
        "identityservice", "userservice", "organizationservice", "documentservice", "caseservice",
        "workflowservice", "notificationservice", "searchservice", "reportingservice", "auditservice",
    ];

    private TestUpstreams? _upstreams;
    private WebApplicationFactory<Program>? _gateway;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _upstreams = await TestUpstreams.StartAsync(ServiceNames);

        _gateway = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(_upstreams.Endpoints)));
        Client = _gateway.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        _gateway?.Dispose();

        if (_upstreams is not null)
        {
            await _upstreams.DisposeAsync();
        }
    }
}

/// <summary>One real HTTP upstream per service name, each answering every request with its own name.</summary>
public sealed class TestUpstreams : IAsyncDisposable
{
    private readonly List<WebApplication> _apps = [];

    /// <summary>The addresses in the form Aspire's <c>services__{name}__http__0</c> variables become in configuration.</summary>
    public Dictionary<string, string?> Endpoints { get; } = [];

    public static async Task<TestUpstreams> StartAsync(IEnumerable<string> serviceNames)
    {
        var upstreams = new TestUpstreams();

        foreach (var name in serviceNames)
        {
            var app = WebApplication.CreateBuilder().Build();
            app.Urls.Add("http://127.0.0.1:0");
            app.MapFallback(async context => await context.Response.WriteAsync(name));
            await app.StartAsync();

            upstreams._apps.Add(app);
            upstreams.Endpoints[$"services:{name}:http:0"] =
                app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        }

        return upstreams;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var app in _apps)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}

public sealed class GatewayForwardingTests : IClassFixture<GatewayWithUpstreamsFixture>
{
    private readonly GatewayWithUpstreamsFixture _fixture;

    public GatewayForwardingTests(GatewayWithUpstreamsFixture fixture) => _fixture = fixture;

    /// <summary>Route prefix (src/Gateway/appsettings.json) and the service that must answer it.</summary>
    public static TheoryData<string, string> Routes => new()
    {
        { "/api/v1/identity/login", "identityservice" },
        { "/api/v1/users/me", "userservice" },
        { "/api/v1/organizations", "organizationservice" },
        { "/api/v1/documents", "documentservice" },
        { "/api/v1/cases", "caseservice" },
        { "/api/v1/workflows/instances", "workflowservice" },
        { "/api/v1/notifications", "notificationservice" },
        { "/api/v1/search", "searchservice" },
        { "/api/v1/reports/dashboard", "reportingservice" },
        { "/api/v1/audit", "auditservice" },
    };

    [Fact]
    public void Every_gateway_route_is_covered_by_a_case_below()
    {
        // Guards the table above: a new service route that is not added to it would otherwise go untested.
        var covered = Routes.Select(row => (string)row[1]!).OrderBy(name => name);

        Assert.Equal(GatewayWithUpstreamsFixture.ServiceNames.OrderBy(name => name), covered);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_request_reaches_the_upstream_for_its_route(string path, string expectedService)
    {
        var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedService, await response.Content.ReadAsStringAsync());
    }
}
