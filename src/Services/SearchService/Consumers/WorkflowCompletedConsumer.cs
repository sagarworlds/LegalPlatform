using System;
using System.Threading.Tasks;
using Contracts;
using Elastic.Clients.Elasticsearch;
using MassTransit;
using SearchService.Domain;
using SearchService.Infrastructure;

namespace SearchService.Consumers;

public class WorkflowCompletedConsumer : IConsumer<WorkflowCompletedIntegrationEvent>
{
    private readonly ElasticsearchClient _esClient;
    private readonly ISearchIndexInitializer _indexInitializer;

    public WorkflowCompletedConsumer(ElasticsearchClient esClient, ISearchIndexInitializer indexInitializer)
    {
        _esClient = esClient;
        _indexInitializer = indexInitializer;
    }

    public async Task Consume(ConsumeContext<WorkflowCompletedIntegrationEvent> context)
    {
        var @event = context.Message;

        await _indexInitializer.EnsureIndexAsync(context.CancellationToken);

        var item = new SearchItem(
            id: @event.WorkflowInstanceId.ToString(),
            tenantId: @event.TenantId,
            title: $"Workflow Completed: {@event.Title}",
            description: $"Workflow instance for {@event.EntityType} {@event.EntityId} completed with status {@event.Status}.",
            type: "Workflow"
        );

        var response = await _esClient.IndexAsync(
            item,
            idx => idx.Index(SearchIndexInitializer.IndexName),
            context.CancellationToken);

        if (!response.IsValidResponse)
        {
            var reason = response.ElasticsearchServerError?.Error?.Reason ?? response.DebugInformation;
            throw new InvalidOperationException($"Failed to index completed workflow '{item.Id}': {reason}");
        }
    }
}
