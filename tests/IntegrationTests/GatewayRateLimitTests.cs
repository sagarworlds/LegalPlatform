using System.Net;
using Gateway.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntegrationTests;

public sealed class GatewayRateLimitTests : IAsyncLifetime
{
    private const string ClientHeader = "X-Test-Client";
    private const int PermitLimit = 3;

    private TestUpstreams? _upstreams;
    private WebApplicationFactory<Program>? _gateway;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _upstreams = await TestUpstreams.StartAsync(["caseservice"]);

        var configuration = new Dictionary<string, string?>(_upstreams.Endpoints)
        {
            [$"{GatewayRateLimitOptions.SectionName}:PermitLimit"] = PermitLimit.ToString(),
            // No queue: a request over the limit is refused at once, so a test never waits for the next window.
            [$"{GatewayRateLimitOptions.SectionName}:QueueLimit"] = "0",
        };

        _gateway = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration));
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, ClientAddressFromHeader>());
        });
        _client = _gateway.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _gateway?.Dispose();

        if (_upstreams is not null)
        {
            await _upstreams.DisposeAsync();
        }
    }

    private Task<HttpResponseMessage> GetAsCaller(string address)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/cases");
        request.Headers.Add(ClientHeader, address);
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task A_client_is_refused_once_it_has_used_its_requests_for_the_window()
    {
        for (var i = 0; i < PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await GetAsCaller("10.0.0.1")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetAsCaller("10.0.0.1")).StatusCode);
    }

    [Fact]
    public async Task One_client_using_up_its_requests_does_not_limit_another()
    {
        for (var i = 0; i <= PermitLimit; i++)
        {
            await GetAsCaller("10.0.0.1");
        }

        Assert.Equal(HttpStatusCode.OK, (await GetAsCaller("10.0.0.2")).StatusCode);
    }

    [Fact]
    public void The_defaults_are_100_requests_a_minute_with_ten_allowed_to_wait()
    {
        var defaults = new GatewayRateLimitOptions();

        Assert.Equal((100, 60, 10), (defaults.PermitLimit, defaults.WindowSeconds, defaults.QueueLimit));
    }

    [Fact]
    public void An_ipv4_address_reported_as_ipv4_mapped_ipv6_is_the_same_client()
    {
        var plain = GatewayRateLimiting.ClientKey(IPAddress.Parse("203.0.113.7"));
        var mapped = GatewayRateLimiting.ClientKey(IPAddress.Parse("203.0.113.7").MapToIPv6());

        Assert.Equal(plain, mapped);
        Assert.Equal("203.0.113.7", plain);
    }

    [Fact]
    public void Different_addresses_are_different_clients_and_unknown_callers_share_one_bucket()
    {
        Assert.NotEqual(
            GatewayRateLimiting.ClientKey(IPAddress.Parse("203.0.113.7")),
            GatewayRateLimiting.ClientKey(IPAddress.Parse("203.0.113.8")));
        Assert.Equal(GatewayRateLimiting.UnknownClient, GatewayRateLimiting.ClientKey(null));
    }

    [Theory]
    [InlineData("PermitLimit", "0")]
    [InlineData("WindowSeconds", "0")]
    [InlineData("QueueLimit", "-1")]
    public void An_unusable_limit_stops_the_gateway_at_startup_rather_than_failing_requests(string setting, string value)
    {
        using var gateway = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?> { [$"{GatewayRateLimitOptions.SectionName}:{setting}"] = value })));

        var failure = Record.Exception(() => gateway.CreateClient());

        Assert.NotNull(failure);
        Assert.Contains(GatewayRateLimitOptions.SectionName, failure.ToString());
    }

    /// <summary>
    /// TestServer has no network peer, so this lets a test choose the caller's address with a header. It runs before the
    /// gateway's own middleware, like the forwarded-headers middleware does in a deployment behind a proxy.
    /// </summary>
    private sealed class ClientAddressFromHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(ClientHeader, out var address))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address.ToString());
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
