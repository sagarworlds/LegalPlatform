using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NotificationService.Domain;
using NotificationService.Infrastructure;

namespace NotificationService.Providers;

public interface INotificationDispatcher
{
    Task DispatchAsync(Notification notification);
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

    /// <exception cref="NotificationDeliveryException">
    /// No provider is registered for the channel, or the provider could not deliver. Nothing is stored in that case: the
    /// exception makes the message bus retry the whole message (and finally park it in the error queue), and the notification
    /// is recorded once it has actually been sent. Previously a failed send was recorded as "Failed" and the message
    /// acknowledged, so the notification was never retried and was effectively lost.
    /// </exception>
    public async Task DispatchAsync(Notification notification)
    {
        _logger.LogInformation("Routing notification {NotificationId} for User {UserId} via channel {Channel}", notification.Id, notification.UserId, notification.Channel);

        var provider = _providers.FirstOrDefault(p => p.Channel.Equals(notification.Channel, System.StringComparison.OrdinalIgnoreCase));
        if (provider is null)
        {
            throw new NotificationDeliveryException(notification, $"No provider is registered for channel '{notification.Channel}'.");
        }

        if (!await provider.SendAsync(notification))
        {
            throw new NotificationDeliveryException(notification, $"The '{notification.Channel}' provider failed to deliver the notification.");
        }

        notification.Status = "Sent";
        notification.SentDate = DateTime.UtcNow;

        _dbContext.Notifications.Add(notification);
        await _dbContext.SaveChangesAsync();
    }
}

/// <summary>A notification could not be delivered; thrown so the message bus retries rather than dropping it.</summary>
public sealed class NotificationDeliveryException : Exception
{
    public NotificationDeliveryException(Notification notification, string message)
        : base($"{message} (notification {notification.Id}, channel {notification.Channel})")
    {
    }
}
