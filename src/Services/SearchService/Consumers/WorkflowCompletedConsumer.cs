using MassTransit;
using Contracts;
using SearchService.Domain;
using SearchService.Indexing;

namespace SearchService.Consumers;

public class WorkflowCompletedConsumer : IConsumer<WorkflowCompletedIntegrationEvent>
{
    private readonly ISearchIndex _index;

    public WorkflowCompletedConsumer(ISearchIndex index)
    {
        _index = index;
    }

    public async Task Consume(ConsumeContext<WorkflowCompletedIntegrationEvent> context)
    {
        var @event = context.Message;

        var item = new SearchItem(
            id: @event.WorkflowInstanceId.ToString(),
            tenantId: @event.TenantId,
            title: $"Workflow Completed: {@event.Title}",
            description: $"Workflow instance for {@event.EntityType} {@event.EntityId} completed with status {@event.Status}.",
            type: SearchItemTypes.Workflow
        );

        await _index.IndexAsync(item, context.CancellationToken);
    }
}
