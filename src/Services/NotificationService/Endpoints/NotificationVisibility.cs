using System;
using System.Linq;
using NotificationService.Domain;
using ServiceDefaults.Security;

namespace NotificationService.Endpoints;

internal static class NotificationVisibility
{
    /// <summary>
    /// The notices addressed to the caller. Those addressed to nobody in particular are about the firm's work, so only
    /// staff and compliance officers get them as well.
    /// </summary>
    public static IQueryable<Notification> VisibleTo(this IQueryable<Notification> notifications, UserContext user)
    {
        var seesInternal = user.SeesAllRecords();
        return notifications.Where(n => n.TenantId == user.TenantId &&
            (n.UserId == user.UserId || (seesInternal && n.UserId == Guid.Empty)));
    }
}
