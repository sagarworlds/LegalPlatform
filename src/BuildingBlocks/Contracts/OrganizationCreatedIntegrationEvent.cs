using EventBus.Events;

namespace Contracts;

public record OrganizationCreatedIntegrationEvent : IntegrationEvent
{
    public Guid OrganizationId { get; init; }
    public string Name { get; init; } = string.Empty;
    public Guid TenantId { get; init; }
    public string TenantKey { get; init; } = string.Empty;
}
