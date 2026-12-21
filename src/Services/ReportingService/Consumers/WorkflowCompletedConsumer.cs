using System;
using System.Threading.Tasks;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Contracts;
using ReportingService.Domain;
using ReportingService.Infrastructure;

namespace ReportingService.Consumers;

public class WorkflowCompletedConsumer : IConsumer<WorkflowCompletedIntegrationEvent>
{
    private readonly ReportingDbContext _dbContext;

    public WorkflowCompletedConsumer(ReportingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task Consume(ConsumeContext<WorkflowCompletedIntegrationEvent> context)
    {
        var @event = context.Message;

        // One metric row per event, keyed by the event's id: a redelivered event must not be counted twice.
        if (await _dbContext.MetricAggregates.AnyAsync(m => m.Id == @event.Id, context.CancellationToken))
        {
            return;
        }

        var aggregate = new MetricAggregate(
            @event.Id,
            @event.TenantId,
            metricName: "WorkflowsCompleted",
            value: 1
        );

        _dbContext.MetricAggregates.Add(aggregate);
        await _dbContext.SaveChangesAsync(context.CancellationToken);
    }
}
