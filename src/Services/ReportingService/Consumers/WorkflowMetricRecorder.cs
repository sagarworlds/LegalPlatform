using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReportingService.Domain;
using ReportingService.Infrastructure;

namespace ReportingService.Consumers;

internal static class WorkflowMetricRecorder
{
    public static async Task RecordOnceAsync(
        ReportingDbContext dbContext,
        Guid workflowInstanceId,
        Guid tenantId,
        string metricName,
        CancellationToken cancellationToken)
    {
        if (workflowInstanceId == Guid.Empty)
        {
            return;
        }

        var alreadyProcessed = await dbContext.ProcessedWorkflowMetrics
            .AsNoTracking()
            .AnyAsync(p => p.WorkflowInstanceId == workflowInstanceId && p.MetricName == metricName, cancellationToken);

        if (alreadyProcessed)
        {
            return;
        }

        var processed = new ProcessedWorkflowMetric(Guid.NewGuid(), workflowInstanceId, metricName, tenantId);
        var aggregate = new MetricAggregate(Guid.NewGuid(), tenantId, metricName, value: 1);

        dbContext.ProcessedWorkflowMetrics.Add(processed);
        dbContext.MetricAggregates.Add(aggregate);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            dbContext.Entry(processed).State = EntityState.Detached;
            dbContext.Entry(aggregate).State = EntityState.Detached;
        }
    }
}
