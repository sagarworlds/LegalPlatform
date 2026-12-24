using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using SearchService.Indexing;
using ServiceDefaults.Paging;
using ServiceDefaults.Security;

namespace SearchService.Endpoints;

public static class SearchEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Also rejects tokens without an organization claim (403) before any handler runs.
        endpoints.MapGet("/api/v1/search", SearchAsync).RequireAuthorization(Policies.StaffComplianceAndClients);
        return endpoints;
    }

    /// <param name="q">Text to look for (required).</param>
    /// <param name="type">Optional exact item type: Case, Document or Workflow.</param>
    /// <param name="from">Hits to skip, for paging. Defaults to 0.</param>
    /// <param name="size">Hits to return, between 1 and <see cref="MaxPageSize"/>. Defaults to <see cref="DefaultPageSize"/>.</param>
    internal static async Task<IResult> SearchAsync(
        string? q,
        string? type,
        int? from,
        int? size,
        UserContext user,
        ISearchIndex index,
        ILoggerFactory loggerFactory)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["A search text is required."] });
        }

        // Results are always limited to the caller's tenant by the query itself, and for a client to what they own,
        // so search never shows more than the other services would. Paging is only bounded here so one request cannot
        // ask the cluster for an unbounded result set.
        var page = PageRequest.Of(from, size, DefaultPageSize, MaxPageSize);
        var query = new SearchQuery(
            user.TenantId,
            q.Trim(),
            string.IsNullOrWhiteSpace(type) ? null : type,
            page.From,
            page.Size,
            OwnerId: user.SeesAllRecords() ? null : user.UserId);

        try
        {
            return Results.Ok(await index.SearchAsync(query));
        }
        catch (SearchIndexException ex)
        {
            // The cause (cluster address, error text) is logged, not returned to the caller.
            loggerFactory.CreateLogger(typeof(SearchEndpoints).FullName!).LogError(ex, "Search failed for tenant {TenantId}.", user.TenantId);
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Search is temporarily unavailable",
                detail: "Please try again shortly.");
        }
    }
}
