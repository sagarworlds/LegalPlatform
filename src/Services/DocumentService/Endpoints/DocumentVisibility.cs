using System.Linq;
using DocumentService.Domain;
using ServiceDefaults.Security;

namespace DocumentService.Endpoints;

/// <summary>
/// The documents the caller may see and add versions to: every document of their organization for staff and compliance
/// officers, otherwise only the ones they uploaded. Who may upload at all is decided by the route's policy.
/// </summary>
internal static class DocumentVisibility
{
    public static IQueryable<Document> VisibleTo(this IQueryable<Document> documents, UserContext user)
    {
        var inTenant = documents.Where(d => d.TenantId == user.TenantId);
        return user.SeesAllRecords() ? inTenant : inTenant.Where(d => d.OwnerId == user.UserId);
    }

    public static IQueryable<DocumentVersion> VisibleTo(this IQueryable<DocumentVersion> versions, UserContext user)
    {
        var inTenant = versions.Where(v => v.Document.TenantId == user.TenantId);
        return user.SeesAllRecords() ? inTenant : inTenant.Where(v => v.Document.OwnerId == user.UserId);
    }
}
