using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using NotificationService.Infrastructure;
using ServiceDefaults.Paging;
using ServiceDefaults.Security;

namespace NotificationService.Endpoints;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TenantMember rejects tokens without an organization claim (403) before any handler runs.
        var group = endpoints.MapGroup("/api/v1/notifications").RequireAuthorization(Policies.TenantMember);

        group.MapGet("/", GetNotificationsAsync);
        group.MapGet("/unread-count", GetUnreadCountAsync);
        group.MapPost("/{id:guid}/read", MarkAsReadAsync);

        return endpoints;
    }

    /// <summary>The caller's notifications, newest first.</summary>
    /// <param name="from">Notifications to skip, for paging.</param>
    /// <param name="size">Notifications to return (1-100, default 20).</param>
    internal static async Task<IResult> GetNotificationsAsync(
        int? from,
        int? size,
        UserContext user,
        NotificationDbContext dbContext)
    {
        var page = PageRequest.Of(from, size);

        // Id breaks ties so pages stay stable when several notices share a creation time.
        var notifications = await dbContext.Notifications
            .AsNoTracking()
            .VisibleTo(user)
            .OrderByDescending(n => n.CreatedDate)
            .ThenBy(n => n.Id)
            .Skip(page.From)
            .Take(page.Size)
            .ToListAsync();

        return Results.Ok(notifications);
    }

    /// <summary>How many of the caller's notifications are unread, across all pages.</summary>
    internal static async Task<IResult> GetUnreadCountAsync(
        UserContext user,
        NotificationDbContext dbContext)
    {
        var count = await dbContext.Notifications.VisibleTo(user).CountAsync(n => !n.IsRead);

        return Results.Ok(new { Count = count });
    }

    internal static async Task<IResult> MarkAsReadAsync(
        Guid id,
        UserContext user,
        NotificationDbContext dbContext)
    {
        var notification = await dbContext.Notifications
            .VisibleTo(user)
            .FirstOrDefaultAsync(n => n.Id == id);

        if (notification == null)
        {
            return Results.NotFound();
        }

        notification.IsRead = true;
        await dbContext.SaveChangesAsync();

        return Results.Ok(notification);
    }
}
