using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NotificationService.Domain;
using NotificationService.Infrastructure;
using NotificationService.Providers;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

public class NotificationDispatcherTests : IDisposable
{
    private readonly SqliteDatabase<NotificationDbContext> _database = new();

    public void Dispose() => _database.Dispose();

    private sealed class FakeProvider : INotificationProvider
    {
        private readonly bool _succeeds;

        public FakeProvider(string channel, bool succeeds)
        {
            Channel = channel;
            _succeeds = succeeds;
        }

        public string Channel { get; }
        public int Sent { get; private set; }

        public Task<bool> SendAsync(Notification notification)
        {
            Sent++;
            return Task.FromResult(_succeeds);
        }
    }

    private static Notification NewNotification(string channel) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), channel, "Subject", "Message", "Normal");

    private async Task DispatchAsync(Notification notification, params INotificationProvider[] providers)
    {
        using var db = _database.NewContext();
        var dispatcher = new NotificationDispatcher(providers, db, NullLogger<NotificationDispatcher>.Instance);
        await dispatcher.DispatchAsync(notification);
    }

    [Fact]
    public async Task A_delivered_notification_is_stored_as_sent()
    {
        var notification = NewNotification("Email");

        await DispatchAsync(notification, new FakeProvider("Email", succeeds: true));

        using var db = _database.NewContext();
        var stored = await db.Notifications.SingleAsync();
        stored.Status.Should().Be("Sent");
        stored.SentDate.Should().NotBeNull();
    }

    [Fact]
    public async Task A_failed_delivery_throws_so_the_bus_retries_instead_of_the_notification_being_lost()
    {
        var provider = new FakeProvider("Email", succeeds: false);

        var act = () => DispatchAsync(NewNotification("Email"), provider);

        await act.Should().ThrowAsync<NotificationDeliveryException>().WithMessage("*Email*");
        provider.Sent.Should().Be(1);
        using var db = _database.NewContext();
        (await db.Notifications.CountAsync()).Should().Be(0, "nothing is recorded as delivered when it was not");
    }

    [Fact]
    public async Task A_channel_with_no_provider_throws_rather_than_acknowledging_a_message_nobody_can_deliver()
    {
        var act = () => DispatchAsync(NewNotification("Fax"), new FakeProvider("Email", succeeds: true));

        await act.Should().ThrowAsync<NotificationDeliveryException>().WithMessage("*Fax*");
    }

    [Fact]
    public async Task The_provider_is_chosen_by_channel_name_ignoring_case()
    {
        var email = new FakeProvider("Email", succeeds: true);
        var slack = new FakeProvider("Slack", succeeds: true);

        await DispatchAsync(NewNotification("slack"), email, slack);

        slack.Sent.Should().Be(1);
        email.Sent.Should().Be(0);
    }
}
