using System;
using System.Threading.Tasks;
using Contracts;
using Elastic.Clients.Elasticsearch;
using MassTransit;
using SearchService.Domain;
using SearchService.Infrastructure;

namespace SearchService.Consumers;

public class WorkflowStepAssignedConsumer : IConsumer<WorkflowStepAssignedIntegrationEvent>
{
    private readonly ElasticsearchClient _esClient;
    private readonly ISearchIndexInitializer _indexInitializer;

    public WorkflowStepAssignedConsumer(ElasticsearchClient esClient, ISearchIndexInitializer indexInitializer)
    {
        _esClient = esClient;
        _indexInitializer = indexInitializer;
    }

    public async Task Consume(ConsumeContext<WorkflowStepAssignedIntegrationEvent> context)
    {
        var @event = context.Message;

        await _indexInitializer.EnsureIndexAsync(context.CancellationToken);

        var item = new SearchItem(
            id: @event.WorkflowInstanceId.ToString(),
            tenantId: @event.TenantId,
            title: $"Workflow Step: {@event.StepName}",
            description: $"Workflow instance active for {@event.EntityType} (ID: {@event.EntityId}) assigned to role {@event.AssignedRole}.",
            type: "Workflow"
        );

        var response = await _esClient.IndexAsync(
            item,
            idx => idx.Index(SearchIndexInitializer.IndexName),
            context.CancellationToken);

        if (!response.IsValidResponse)
        {
            var reason = response.ElasticsearchServerError?.Error?.Reason ?? response.DebugInformation;
            throw new InvalidOperationException($"Failed to index workflow step '{item.Id}': {reason}");
        }
    }
}
