using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ServiceEndpoints.Tests.Support;

public sealed record RecordedRequest(string Method, string Path, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
}

/// <summary>
/// A tiny stand-in for the few Elasticsearch endpoints SearchService uses, served over real HTTP so the real client (and
/// therefore the real request bodies) is exercised. It records every request, which is how the tests check the index
/// mapping and the query that would be sent to a cluster.
/// </summary>
public sealed class FakeElasticsearch : IAsyncDisposable
{
    private const string IndexPath = "/legal-items-v1";

    private readonly WebApplication _app;

    public List<RecordedRequest> Requests { get; } = [];

    /// <summary>What a HEAD on the index answers: 200 when true, 404 when false. Creating the index flips it to true.</summary>
    public bool IndexExists { get; set; }

    /// <summary>Makes every non-HEAD request fail with this status and an Elasticsearch-style error body.</summary>
    public int? FailWithStatus { get; set; }

    /// <summary>Makes only the index-creation request fail with an "already exists" conflict (as a concurrent creator would cause).</summary>
    public bool CreateReportsAlreadyExists { get; set; }

    public string SearchResponse { get; set; } = EmptyHits;

    public Uri Address { get; }

    public const string EmptyHits =
        """{"took":1,"timed_out":false,"_shards":{"total":1,"successful":1,"skipped":0,"failed":0},"hits":{"total":{"value":0,"relation":"eq"},"max_score":null,"hits":[]}}""";

    private FakeElasticsearch(WebApplication app, Uri address)
    {
        _app = app;
        Address = address;
    }

    public static async Task<FakeElasticsearch> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();

        FakeElasticsearch? fake = null;
        app.Run(context => fake!.HandleAsync(context));

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        fake = new FakeElasticsearch(app, new Uri(address));
        return fake;
    }

    private async Task HandleAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var request = new RecordedRequest(context.Request.Method, context.Request.Path.Value ?? "", body);
        Requests.Add(request);

        // The 8.x client refuses to talk to a server that does not identify itself as Elasticsearch.
        context.Response.Headers["X-Elastic-Product"] = "Elasticsearch";
        context.Response.ContentType = "application/json";

        if (request.Method == "HEAD")
        {
            context.Response.StatusCode = IndexExists ? 200 : 404;
            return;
        }

        if (FailWithStatus is { } failure)
        {
            context.Response.StatusCode = failure;
            await context.Response.WriteAsync($$"""{"error":{"root_cause":[],"type":"simulated_failure","reason":"simulated failure"},"status":{{failure}}}""");
            return;
        }

        if (request.Method == "PUT" && request.Path == IndexPath)
        {
            if (CreateReportsAlreadyExists)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsync("""{"error":{"root_cause":[],"type":"resource_already_exists_exception","reason":"index already exists"},"status":400}""");
                return;
            }

            IndexExists = true;
            await context.Response.WriteAsync("""{"acknowledged":true,"shards_acknowledged":true,"index":"legal-items-v1"}""");
        }
        else if (request.Method == "PUT" && request.Path == $"{IndexPath}/_mapping")
        {
            await context.Response.WriteAsync("""{"acknowledged":true}""");
        }
        else if (request.Path.StartsWith($"{IndexPath}/_doc", StringComparison.Ordinal))
        {
            context.Response.StatusCode = 201;
            await context.Response.WriteAsync("""{"_index":"legal-items-v1","_id":"x","_version":1,"result":"created","_shards":{"total":1,"successful":1,"failed":0},"_seq_no":0,"_primary_term":1}""");
        }
        else if (request.Path == $"{IndexPath}/_search")
        {
            await context.Response.WriteAsync(SearchResponse);
        }
        else
        {
            context.Response.StatusCode = 404;
            await context.Response.WriteAsync("""{"error":{"root_cause":[],"type":"unexpected_request","reason":"not handled by the fake"},"status":404}""");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
