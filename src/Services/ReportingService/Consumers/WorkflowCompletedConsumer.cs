using System.Threading.Tasks;
using Contracts;
using MassTransit;
using ReportingService.Infrastructure;

namespace ReportingService.Consumers;

public class WorkflowCompletedConsumer : IConsumer<WorkflowCompletedIntegrationEvent>
{
    private readonly ReportingDbContext _dbContext;

    public WorkflowCompletedConsumer(ReportingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task Consume(ConsumeContext<WorkflowCompletedIntegrationEvent> context)
    {
        var @event = context.Message;
        return WorkflowMetricRecorder.RecordOnceAsync(
            _dbContext,
            @event.WorkflowInstanceId,
            @event.TenantId,
            metricName: "WorkflowsCompleted",
            context.CancellationToken);
    }
}
