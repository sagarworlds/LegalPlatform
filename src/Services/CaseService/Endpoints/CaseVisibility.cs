using System.Linq;
using CaseService.Domain;
using ServiceDefaults.Security;

namespace CaseService.Endpoints;

internal static class CaseVisibility
{
    /// <summary>
    /// The cases the caller may read: every case of their organization for staff and compliance officers, otherwise only
    /// the ones recording them as the client.
    /// </summary>
    public static IQueryable<Case> VisibleTo(this IQueryable<Case> cases, UserContext user)
    {
        var inTenant = cases.Where(c => c.TenantId == user.TenantId);
        return user.SeesAllRecords() ? inTenant : inTenant.Where(c => c.ClientId == user.UserId);
    }
}
