using System;
using System.Linq;
using System.Threading.Tasks;
using Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ReportingService.Infrastructure;

namespace ReportingService.Endpoints;

public static class ReportingEndpoints
{
    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/reports/dashboard", GetDashboardStatsAsync).RequireAuthorization();
        return endpoints;
    }

    private static async Task<IResult> GetDashboardStatsAsync(
        HttpContext httpContext,
        ReportingDbContext dbContext)
    {
        if (!httpContext.TryGetUserContext(out _, out var tenantId))
        {
            return httpContext.TryGetUserId(out _) ? Results.Forbid() : Results.Unauthorized();
        }

        if (!httpContext.User.HasAnyRole(PlatformRoles.ReportingAllowed))
        {
            return Results.Forbid();
        }

        var totals = await dbContext.MetricAggregates
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .GroupBy(m => m.MetricName)
            .Select(g => new { MetricName = g.Key, Total = g.Sum(x => x.Value) })
            .ToListAsync();

        var workflowsAssigned = totals.FirstOrDefault(t => t.MetricName == "WorkflowsAssigned")?.Total ?? 0;
        var workflowsCompleted = totals.FirstOrDefault(t => t.MetricName == "WorkflowsCompleted")?.Total ?? 0;

        var stats = new
        {
            WorkflowsAssigned = workflowsAssigned,
            WorkflowsCompleted = workflowsCompleted,
            CompletionRate = workflowsAssigned > 0
                ? Math.Min(100.0, (double)workflowsCompleted / workflowsAssigned * 100)
                : 0.0,
            LastUpdated = DateTime.UtcNow
        };

        return Results.Ok(stats);
    }
}
