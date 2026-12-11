using EventBus;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ServiceEndpoints.Tests;

public class EventBusConfigurationTests
{
    private static IConfiguration Config(string? rabbitmq) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:rabbitmq"] = rabbitmq })
            .Build();

    [Fact]
    public void Reads_the_broker_address()
    {
        EventBusDefaults.RabbitMqUri(Config("amqp://user:pw@broker.internal:5672")).Should().Be(new Uri("amqp://user:pw@broker.internal:5672"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_broker_address_stops_the_service_instead_of_falling_back_to_localhost_with_guest(string? value)
    {
        var act = () => EventBusDefaults.RabbitMqUri(Config(value));

        act.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:rabbitmq*");
    }

    [Fact]
    public void An_address_that_is_not_a_url_is_rejected_without_repeating_it_in_the_message()
    {
        // A broker URL carries the password, and messages end up in logs.
        var act = () => EventBusDefaults.RabbitMqUri(Config("not a url but it holds s3cret-password"));

        var message = act.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().Contain("ConnectionStrings:rabbitmq").And.NotContain("s3cret-password");
    }

    [Fact]
    public void Registering_the_bus_without_a_broker_address_fails_at_registration_not_when_the_bus_starts()
    {
        var act = () => new ServiceCollection().AddEventBus("SomeService", new ConfigurationBuilder().Build());

        act.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:rabbitmq*");
    }
}
