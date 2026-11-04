using MassTransit;
using Contracts;
using SearchService.Domain;
using SearchService.Indexing;

namespace SearchService.Consumers;

public class WorkflowStepAssignedConsumer : IConsumer<WorkflowStepAssignedIntegrationEvent>
{
    private readonly ISearchIndex _index;

    public WorkflowStepAssignedConsumer(ISearchIndex index)
    {
        _index = index;
    }

    /// <summary>
    /// Indexing replaces the entry with the same id, so this is idempotent. A failure throws (see <see cref="SearchIndexException"/>)
    /// so the bus retries the message; the old code ignored the response and acknowledged messages that were never indexed.
    /// </summary>
    public async Task Consume(ConsumeContext<WorkflowStepAssignedIntegrationEvent> context)
    {
        var @event = context.Message;

        var item = new SearchItem(
            id: @event.WorkflowInstanceId.ToString(),
            tenantId: @event.TenantId,
            title: $"Workflow Step: {@event.StepName}",
            description: $"Workflow instance active for {@event.EntityType} (ID: {@event.EntityId}) assigned to role {@event.AssignedRole}.",
            type: SearchItemTypes.Workflow
        );

        await _index.IndexAsync(item, context.CancellationToken);
    }
}
