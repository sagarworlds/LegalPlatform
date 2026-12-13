using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Yarp.ReverseProxy.Forwarder;

namespace IntegrationTests;

public class GatewayRoutingTests : IClassFixture<GatewayRoutingTests.GatewayWebApplicationFactory>
{
    private readonly GatewayWebApplicationFactory _factory;

    public GatewayRoutingTests(GatewayWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("POST", "/api/v1/identity/login")]
    [InlineData("GET", "/api/v1/users/123")]
    [InlineData("GET", "/api/v1/organizations/123")]
    [InlineData("GET", "/api/v1/documents")]
    [InlineData("GET", "/api/v1/cases")]
    [InlineData("GET", "/api/v1/workflows/templates")]
    [InlineData("GET", "/api/v1/notifications")]
    [InlineData("GET", "/api/v1/search?q=test")]
    [InlineData("GET", "/api/v1/reports/dashboard")]
    [InlineData("GET", "/api/v1/audit")]
    public async Task Gateway_Routes_AreMapped_AndResolved(string method, string path)
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Gateway_UnmappedRoute_Returns_NotFound()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/v1/nonexistent");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    public sealed class GatewayWebApplicationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                string[] services =
                [
                    "identityservice",
                    "userservice",
                    "organizationservice",
                    "documentservice",
                    "caseservice",
                    "workflowservice",
                    "notificationservice",
                    "searchservice",
                    "reportingservice",
                    "auditservice"
                ];

                var inMemorySettings = new Dictionary<string, string?>();
                for (var i = 0; i < services.Length; i++)
                {
                    inMemorySettings[$"services:{services[i]}:http:0"] = $"http://127.0.0.1:{5100 + i}";
                }

                config.AddInMemoryCollection(inMemorySettings);
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IForwarderHttpClientFactory>();
                services.AddSingleton<IForwarderHttpClientFactory, StubForwarderHttpClientFactory>();
            });
        }
    }

    private sealed class StubForwarderHttpClientFactory : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context)
        {
            return new HttpMessageInvoker(new StubDownstreamHandler(), disposeHandler: true);
        }
    }

    private sealed class StubDownstreamHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            // Confirm service discovery resolved the logical hostname to the configured endpoint.
            if (request.RequestUri is null || request.RequestUri.Host != "127.0.0.1")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"Resolved:{request.RequestUri}")
            };
            return Task.FromResult(response);
        }
    }
}
