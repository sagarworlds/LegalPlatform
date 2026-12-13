using System.Threading.Tasks;
using Contracts;
using MassTransit;
using ReportingService.Infrastructure;

namespace ReportingService.Consumers;

public class WorkflowStepAssignedConsumer : IConsumer<WorkflowStepAssignedIntegrationEvent>
{
    private readonly ReportingDbContext _dbContext;

    public WorkflowStepAssignedConsumer(ReportingDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task Consume(ConsumeContext<WorkflowStepAssignedIntegrationEvent> context)
    {
        var @event = context.Message;
        return WorkflowMetricRecorder.RecordOnceAsync(
            _dbContext,
            @event.WorkflowInstanceId,
            @event.TenantId,
            metricName: "WorkflowsAssigned",
            context.CancellationToken);
    }
}
