using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NotificationService.Domain;
using NotificationService.Infrastructure;
using Npgsql;

namespace NotificationService.Providers;

public interface INotificationDispatcher
{
    Task DispatchAsync(Notification notification, CancellationToken cancellationToken = default);
}

public class NotificationDispatcher : INotificationDispatcher
{
    private readonly IEnumerable<INotificationProvider> _providers;
    private readonly NotificationDbContext _dbContext;
    private readonly ILogger<NotificationDispatcher> _logger;

    public NotificationDispatcher(
        IEnumerable<INotificationProvider> providers,
        NotificationDbContext dbContext,
        ILogger<NotificationDispatcher> logger)
    {
        _providers = providers;
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task DispatchAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Routing notification {NotificationId} for User {UserId} via channel {Channel}",
            notification.Id, notification.UserId, notification.Channel);

        var (target, reusedExisting) = await AcquireNotificationRecordAsync(notification, cancellationToken);
        if (target == null)
        {
            return;
        }

        var provider = _providers.FirstOrDefault(p => p.Channel.Equals(target.Channel, StringComparison.OrdinalIgnoreCase));
        if (provider == null)
        {
            _logger.LogWarning("No registered provider found for channel: {Channel}. Marking notification as failed.", target.Channel);
            target.Status = "Failed";
            await _dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        try
        {
            var success = await provider.SendAsync(target, cancellationToken);
            target.Status = success ? "Sent" : "Failed";
            target.SentDate = success ? DateTime.UtcNow : null;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            if (!reusedExisting)
            {
                target.RetryCount++;
            }

            target.Status = "Failed";
            await _dbContext.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<(Notification? Target, bool ReusedExisting)> AcquireNotificationRecordAsync(
        Notification notification,
        CancellationToken cancellationToken)
    {
        if (!notification.SourceEventId.HasValue)
        {
            _dbContext.Notifications.Add(notification);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return (notification, false);
        }

        var existing = await _dbContext.Notifications.FirstOrDefaultAsync(
            n => n.SourceEventId == notification.SourceEventId && n.Channel == notification.Channel,
            cancellationToken);

        if (existing != null)
        {
            return PrepareExistingForDispatch(existing);
        }

        _dbContext.Notifications.Add(notification);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return (notification, false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _dbContext.Entry(notification).State = EntityState.Detached;
            var raced = await _dbContext.Notifications.FirstOrDefaultAsync(
                n => n.SourceEventId == notification.SourceEventId && n.Channel == notification.Channel,
                cancellationToken);

            return raced != null ? PrepareExistingForDispatch(raced) : (null, false);
        }
    }

    private (Notification? Target, bool ReusedExisting) PrepareExistingForDispatch(Notification existing)
    {
        if (string.Equals(existing.Status, "Sent", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation(
                "Skipping duplicate notification for SourceEventId {SourceEventId} on channel {Channel}; already sent ({NotificationId}).",
                existing.SourceEventId, existing.Channel, existing.Id);
            return (null, true);
        }

        existing.RetryCount++;
        return (existing, true);
    }
}
