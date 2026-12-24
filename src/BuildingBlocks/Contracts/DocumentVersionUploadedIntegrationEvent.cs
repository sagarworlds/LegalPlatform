using EventBus.Events;

namespace Contracts;

/// <summary>
/// A document was uploaded, or a new version of it was. The same event covers both, so a consumer keeping one entry per
/// document simply overwrites it with the latest title, category and file name.
/// </summary>
public record DocumentVersionUploadedIntegrationEvent : IntegrationEvent
{
    public Guid DocumentId { get; init; }
    public Guid VersionId { get; init; }
    public Guid TenantId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public int VersionNumber { get; init; }

    /// <summary>Who owns the document, which is not necessarily who uploaded this version.</summary>
    public Guid OwnerId { get; init; }
}
