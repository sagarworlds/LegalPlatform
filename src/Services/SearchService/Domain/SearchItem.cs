using System;

namespace SearchService.Domain;

public class SearchItem
{
    public string Id { get; set; } = string.Empty;
    public Guid TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public DateTime LastModified { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// The user who may find this item even without seeing all of the organization's records: a case's client or a
    /// document's owner. Null when there is no such user, so only staff and compliance officers find it.
    /// </summary>
    public Guid? OwnerId { get; set; }

    public SearchItem(string id, Guid tenantId, string title, string description, string type, Guid? ownerId = null)
    {
        OwnerId = ownerId;
        Id = id;
        TenantId = tenantId;
        Title = title;
        Description = description;
        Type = type;
        LastModified = DateTime.UtcNow;
    }

    public SearchItem() { }
}

/// <summary>The values of <see cref="SearchItem.Type"/>; the portal's type filter offers exactly these.</summary>
public static class SearchItemTypes
{
    public const string Workflow = "Workflow";
    public const string Case = "Case";
    public const string Document = "Document";
}
