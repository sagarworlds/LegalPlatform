using EventBus;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>
/// Pub/sub fan-out depends on queue names: services that need the same event must each have their own queue. Both the User
/// and the Notification service have a consumer class called UserRegisteredConsumer; with names derived from the class alone
/// they bound one shared queue and every event reached only one of the two services.
/// </summary>
public class EndpointNamingTests
{
    private static string QueueOf<TConsumer>(string serviceName) where TConsumer : class, IConsumer
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@localhost:1" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEventBus(serviceName, configuration, x => x.AddConsumer<TConsumer>());

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IEndpointNameFormatter>().Consumer<TConsumer>();
    }

    [Fact]
    public void Services_with_a_consumer_of_the_same_name_get_different_queues()
    {
        var user = QueueOf<UserService.Consumers.UserRegisteredConsumer>("UserService");
        var notification = QueueOf<NotificationService.Consumers.UserRegisteredConsumer>("NotificationService");

        user.Should().NotBe(notification);
        user.Should().Be("user-service-user-registered");
        notification.Should().Be("notification-service-user-registered");
    }

    [Theory]
    [InlineData("UserService", "user-service")]
    [InlineData("NotificationService", "notification-service")]
    [InlineData("Gateway", "gateway")]
    [InlineData("  AuditService ", "audit-service")]
    public void The_queue_prefix_is_the_kebab_cased_service_name(string serviceName, string expected)
    {
        EventBusDefaults.QueuePrefix(serviceName).Should().Be(expected);
    }

    [Fact]
    public void A_service_name_is_required()
    {
        var act = () => new ServiceCollection().AddEventBus("  ", new ConfigurationBuilder().Build());

        act.Should().Throw<ArgumentException>();
    }
}
