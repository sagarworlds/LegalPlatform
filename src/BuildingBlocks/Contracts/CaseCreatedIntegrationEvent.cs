using EventBus.Events;

namespace Contracts;

/// <summary>A case was opened. Carries what the search index needs, so SearchService never has to call CaseService.</summary>
public record CaseCreatedIntegrationEvent : IntegrationEvent
{
    public Guid CaseId { get; init; }
    public Guid TenantId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string CaseNumber { get; init; } = string.Empty;

    /// <summary>Who the case records as its client, so they can find it in search.</summary>
    public Guid ClientId { get; init; }
}
