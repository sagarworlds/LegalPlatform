using MassTransit;
using Contracts;
using SearchService.Domain;
using SearchService.Indexing;

namespace SearchService.Consumers;

/// <summary>Makes new cases searchable. Previously nothing indexed cases, so searching for one (or filtering by "Case") found nothing.</summary>
public class CaseCreatedConsumer : IConsumer<CaseCreatedIntegrationEvent>
{
    private readonly ISearchIndex _index;

    public CaseCreatedConsumer(ISearchIndex index)
    {
        _index = index;
    }

    public async Task Consume(ConsumeContext<CaseCreatedIntegrationEvent> context)
    {
        var @event = context.Message;

        var item = new SearchItem(
            id: @event.CaseId.ToString(),
            tenantId: @event.TenantId,
            title: @event.Title,
            description: $"{@event.CaseNumber}: {@event.Description}",
            type: SearchItemTypes.Case,
            // An event published before it carried the client has none; the case then stays hidden from clients.
            ownerId: @event.ClientId == Guid.Empty ? null : @event.ClientId
        );

        await _index.IndexAsync(item, context.CancellationToken);
    }
}
