using System;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using NotificationService.Domain;
using NotificationService.Infrastructure;
using Npgsql;

namespace NotificationService.Endpoints;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/notifications").RequireAuthorization();

        group.MapGet("/", GetNotificationsAsync);
        group.MapPost("/{id:guid}/read", MarkAsReadAsync);

        return endpoints;
    }

    public record NotificationDto(
        Guid Id,
        Guid TenantId,
        Guid UserId,
        string Channel,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? RecipientEmail,
        string Subject,
        string Message,
        string Status,
        string Priority,
        DateTime CreatedDate,
        DateTime? SentDate,
        int RetryCount,
        bool IsRead);

    private static async Task<IResult> GetNotificationsAsync(
        HttpContext httpContext,
        NotificationDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        var notifications = await (
            from n in dbContext.Notifications.AsNoTracking()
            where n.TenantId == tenantId && (n.UserId == userId || n.UserId == Guid.Empty)
            join r in dbContext.NotificationReads.AsNoTracking().Where(x => x.UserId == userId)
                on n.Id equals r.NotificationId into readGroup
            from read in readGroup.DefaultIfEmpty()
            orderby n.CreatedDate descending
            select new NotificationDto(
                n.Id,
                n.TenantId,
                n.UserId,
                n.Channel,
                n.UserId == Guid.Empty ? null : n.RecipientEmail,
                n.Subject,
                n.Message,
                n.Status,
                n.Priority,
                n.CreatedDate,
                n.SentDate,
                n.RetryCount,
                n.UserId == userId ? n.IsRead : read != null))
            .ToListAsync();

        return Results.Ok(notifications);
    }

    private static async Task<IResult> MarkAsReadAsync(
        Guid id,
        HttpContext httpContext,
        NotificationDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        var notification = await dbContext.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.TenantId == tenantId && (n.UserId == userId || n.UserId == Guid.Empty));

        if (notification == null)
        {
            return Results.NotFound();
        }

        if (notification.UserId == userId)
        {
            if (!notification.IsRead)
            {
                notification.IsRead = true;
                await dbContext.SaveChangesAsync();
            }
        }
        else
        {
            var alreadyRead = await dbContext.NotificationReads
                .AsNoTracking()
                .AnyAsync(r => r.NotificationId == notification.Id && r.UserId == userId);

            if (!alreadyRead)
            {
                dbContext.NotificationReads.Add(new NotificationRead(Guid.NewGuid(), notification.Id, userId));
                try
                {
                    await dbContext.SaveChangesAsync();
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // Concurrent mark-as-read for the same broadcast notification is idempotent.
                }
            }
        }

        return Results.Ok(ToDto(notification, isRead: true));
    }

    private static NotificationDto ToDto(Notification notification, bool isRead)
    {
        return new NotificationDto(
            notification.Id,
            notification.TenantId,
            notification.UserId,
            notification.Channel,
            notification.UserId == Guid.Empty ? null : notification.RecipientEmail,
            notification.Subject,
            notification.Message,
            notification.Status,
            notification.Priority,
            notification.CreatedDate,
            notification.SentDate,
            notification.RetryCount,
            isRead);
    }

    private static IResult? TryGetUserContextOrError(HttpContext httpContext, out Guid userId, out Guid tenantId)
    {
        if (httpContext.TryGetUserContext(out userId, out tenantId))
        {
            return null;
        }

        return userId == Guid.Empty ? Results.Unauthorized() : Results.Forbid();
    }
}
