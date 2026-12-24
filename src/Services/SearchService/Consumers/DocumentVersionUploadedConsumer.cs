using MassTransit;
using Contracts;
using SearchService.Domain;
using SearchService.Indexing;

namespace SearchService.Consumers;

/// <summary>
/// Keeps one search entry per document, always describing its latest version: a new version has the same document id, so it
/// replaces the previous entry. Only metadata is indexed, not the file content.
/// </summary>
public class DocumentVersionUploadedConsumer : IConsumer<DocumentVersionUploadedIntegrationEvent>
{
    private readonly ISearchIndex _index;

    public DocumentVersionUploadedConsumer(ISearchIndex index)
    {
        _index = index;
    }

    public async Task Consume(ConsumeContext<DocumentVersionUploadedIntegrationEvent> context)
    {
        var @event = context.Message;

        var item = new SearchItem(
            id: @event.DocumentId.ToString(),
            tenantId: @event.TenantId,
            title: @event.Title,
            description: $"{@event.Category}: {@event.FileName} (version {@event.VersionNumber})",
            type: SearchItemTypes.Document,
            // An event published before it carried the owner has none; the document then stays hidden from clients.
            ownerId: @event.OwnerId == Guid.Empty ? null : @event.OwnerId
        );

        await _index.IndexAsync(item, context.CancellationToken);
    }
}
