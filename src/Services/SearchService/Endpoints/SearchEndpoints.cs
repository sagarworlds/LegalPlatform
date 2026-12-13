using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using SearchService.Domain;
using SearchService.Infrastructure;

namespace SearchService.Endpoints;

public static class SearchEndpoints
{
    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/search", SearchAsync).RequireAuthorization();
        return endpoints;
    }

    public record SearchResultDto(
        string Id,
        Guid TenantId,
        string Title,
        string Description,
        string Type,
        DateTime LastModified,
        double Score);

    private static async Task<IResult> SearchAsync(
        string? q,
        string? type,
        HttpContext httpContext,
        ElasticsearchClient esClient,
        ISearchIndexInitializer indexInitializer,
        ILoggerFactory loggerFactory,
        int from = 0,
        int size = 20)
    {
        if (!httpContext.TryGetUserContext(out _, out var tenantId))
        {
            return httpContext.TryGetUserId(out _) ? Results.Forbid() : Results.Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(q))
        {
            return Results.BadRequest(new { Message = "Search query 'q' is required." });
        }

        var safeFrom = Math.Max(0, from);
        var safeSize = Math.Clamp(size, 1, 100);
        var trimmedQuery = q.Trim();
        var logger = loggerFactory.CreateLogger("SearchService.Endpoints.SearchEndpoints");

        try
        {
            await indexInitializer.EnsureIndexAsync(httpContext.RequestAborted);

            var filters = new List<Action<QueryDescriptor<SearchItem>>>
            {
                f => f.Term(t => t.Field(item => item.TenantId).Value(tenantId.ToString()))
            };

            if (!string.IsNullOrWhiteSpace(type))
            {
                var trimmedType = type.Trim();
                filters.Add(f => f.Term(t => t.Field(item => item.Type).Value(trimmedType)));
            }

            var response = await esClient.SearchAsync<SearchItem>(s => s
                .Index(SearchIndexInitializer.IndexName)
                .From(safeFrom)
                .Size(safeSize)
                .Query(query => query
                    .Bool(b => b
                        .Must(m => m.MultiMatch(mm => mm
                            .Fields(new[] { "title", "description" })
                            .Query(trimmedQuery)
                            .Fuzziness(new Fuzziness("AUTO"))))
                        .Filter(filters.ToArray()))),
                httpContext.RequestAborted);

            if (!response.IsValidResponse)
            {
                logger.LogError(
                    "Elasticsearch search failed for tenant {TenantId} (status {Status}): {Reason}. DebugInfo: {DebugInfo}",
                    tenantId,
                    response.ElasticsearchServerError?.Status,
                    response.ElasticsearchServerError?.Error?.Reason,
                    response.DebugInformation);

                return Results.Problem("Search failed.", statusCode: 500);
            }

            var results = response.Hits
                .Where(h => h.Source != null)
                .Select(h => new SearchResultDto(
                    string.IsNullOrEmpty(h.Source!.Id) ? h.Id : h.Source.Id,
                    h.Source.TenantId,
                    h.Source.Title,
                    h.Source.Description,
                    h.Source.Type,
                    h.Source.LastModified,
                    h.Score ?? 0))
                .ToList();

            return Results.Ok(results);
        }
        catch (OperationCanceledException) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected exception during search for tenant {TenantId}.", tenantId);
            return Results.Problem("Search failed.", statusCode: 500);
        }
    }
}
