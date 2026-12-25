using SharedKernel.Domain;

namespace OrganizationService.Domain;

public class Organization : AggregateRoot<Guid>
{
    public string Name { get; set; } = string.Empty;
    public string TenantId { get; private set; } = string.Empty;

    /// <summary>The form of <see cref="TenantId"/> that must be unique (see <see cref="NormalizeTenantId"/>).</summary>
    public string NormalizedTenantId { get; private set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Organization(Guid id, string name, string tenantId, string domain) : base(id)
    {
        Name = name;
        TenantId = tenantId;
        NormalizedTenantId = NormalizeTenantId(tenantId);
        Domain = domain;
        CreatedAt = DateTime.UtcNow;
    }

    /// <summary>"Acme" and "acme " would be read as one organization, so they may not both exist.</summary>
    public static string NormalizeTenantId(string? tenantId) => (tenantId ?? string.Empty).Trim().ToUpperInvariant();

#pragma warning disable CS8618
    protected Organization() { }
#pragma warning restore CS8618
}
