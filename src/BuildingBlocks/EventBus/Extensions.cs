using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using EventBus.Abstractions;
using EventBus.Events;

namespace EventBus;

public static class Extensions
{
    /// <summary>
    /// Registers the event bus for a service that has no database (SearchService). Consumers get the shared retry policy;
    /// events published here go straight to the broker, so a service that also writes to a database should use
    /// <see cref="AddEventBus{TDbContext}"/> instead.
    /// </summary>
    public static IServiceCollection AddEventBus(this IServiceCollection services, string serviceName, IConfiguration configuration, Action<IBusRegistrationConfigurator>? configureConsumers = null)
    {
        return AddBus(services, serviceName, configuration, configureConsumers, useOutbox: null);
    }

    /// <summary>
    /// Registers the event bus with MassTransit's transactional outbox and inbox backed by <typeparamref name="TDbContext"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Publishing: <see cref="IEventBus.PublishAsync{T}"/> stages the event as a row in the service's own database; it is
    /// written by the same <c>SaveChanges</c> as the entity changes, so the data and its events commit or fail together, and
    /// a broker outage no longer fails requests. A background delivery service then publishes the staged rows. Callers must
    /// therefore publish before their <c>SaveChanges</c>, and call <c>SaveChanges</c> even when only publishing: an event
    /// that is staged but never saved is lost.
    /// </para>
    /// <para>
    /// Consuming: each message is recorded in an inbox table, so a redelivered message is not processed twice, and the
    /// consumer's own database writes commit atomically with that record.
    /// </para>
    /// The context's model must include the outbox tables (<see cref="OutboxModelExtensions.AddEventBusOutbox"/>).
    /// </remarks>
    public static IServiceCollection AddEventBus<TDbContext>(this IServiceCollection services, string serviceName, IConfiguration configuration, Action<IBusRegistrationConfigurator>? configureConsumers = null)
        where TDbContext : DbContext
    {
        return AddBus(services, serviceName, configuration, configureConsumers, useOutbox: bus =>
        {
            bus.AddEntityFrameworkOutbox<TDbContext>(outbox =>
            {
                outbox.UsePostgres();
                outbox.UseBusOutbox();
            });

            // Retry wraps the inbox: each attempt re-runs the consumer in a new transaction.
            bus.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                EventBusDefaults.ConfigureRetry(endpoint);
                endpoint.UseEntityFrameworkOutbox<TDbContext>(context);
            });
        });
    }

    private static IServiceCollection AddBus(
        IServiceCollection services,
        string serviceName,
        IConfiguration configuration,
        Action<IBusRegistrationConfigurator>? configureConsumers,
        Action<IBusRegistrationConfigurator>? useOutbox)
    {
        services.AddScoped<IEventBus, MassTransitEventBus>();

        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        // Read now, not when the bus starts, so a service without a broker address fails at startup with a clear message.
        var rabbitUri = EventBusDefaults.RabbitMqUri(configuration);

        services.AddMassTransit(x =>
        {
            // Queue names are prefixed with the service. Without a prefix a consumer class name alone decides the queue, so two
            // services that each have a "UserRegisteredConsumer" bound the same queue and competed for its messages: every event
            // reached only one of them, instead of each service receiving its own copy.
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(EventBusDefaults.QueuePrefix(serviceName), includeNamespace: false));

            configureConsumers?.Invoke(x);

            if (useOutbox is not null)
            {
                useOutbox(x);
            }
            else
            {
                x.AddConfigureEndpointsCallback((_, _, endpoint) => EventBusDefaults.ConfigureRetry(endpoint));
            }

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(rabbitUri);
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }
}

/// <summary>Messaging policies shared by every service, so they are defined (and tested) once.</summary>
public static class EventBusDefaults
{
    public const int RetryLimit = 5;

    /// <summary>Configuration key of the message broker's address (Aspire sets it for every service that references RabbitMQ).</summary>
    public const string RabbitMqConnectionName = "rabbitmq";

    /// <summary>
    /// The broker address from <c>ConnectionStrings:rabbitmq</c>. There is deliberately no fallback to localhost with the
    /// broker's default guest/guest login: a deployment that forgot the setting would start, publish nothing, and pile every
    /// event up in its outbox without a single error. The message never repeats the value, because a broker URL carries the password.
    /// </summary>
    /// <exception cref="InvalidOperationException">The setting is missing or is not an absolute URL.</exception>
    public static Uri RabbitMqUri(IConfiguration configuration)
    {
        var value = configuration.GetConnectionString(RabbitMqConnectionName);

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Missing required configuration value 'ConnectionStrings:{RabbitMqConnectionName}' (the address of the message broker, for example amqp://user:password@host:5672).");
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"ConnectionStrings:{RabbitMqConnectionName} must be an absolute URL such as amqp://user:password@host:5672.");
        }

        return uri;
    }

    /// <summary>"NotificationService" becomes "notification-service", the prefix of every queue that service consumes from.</summary>
    public static string QueuePrefix(string serviceName) =>
        System.Text.RegularExpressions.Regex.Replace(serviceName.Trim(), "(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();

    public static readonly TimeSpan MinRetryInterval = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan MaxRetryInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan RetryIntervalDelta = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Retries a failing consumer with exponential back-off. A message that still fails after <see cref="RetryLimit"/> retries
    /// is moved to the endpoint's <c>_error</c> queue by MassTransit, where it is kept for inspection and replay instead of
    /// being lost or blocking the queue.
    /// </summary>
    public static void ConfigureRetry(IReceiveEndpointConfigurator endpoint) =>
        ConfigureRetry(endpoint, RetryLimit, MinRetryInterval, MaxRetryInterval, RetryIntervalDelta);

    /// <summary>The same policy with explicit timings, so tests can exercise it without waiting out the production back-off.</summary>
    public static void ConfigureRetry(IReceiveEndpointConfigurator endpoint, int retryLimit, TimeSpan minInterval, TimeSpan maxInterval, TimeSpan intervalDelta) =>
        endpoint.UseMessageRetry(retry => retry.Exponential(retryLimit, minInterval, maxInterval, intervalDelta));
}

public static class OutboxModelExtensions
{
    /// <summary>Adds the outbox and inbox tables MassTransit needs to a service's DbContext model.</summary>
    public static ModelBuilder AddEventBusOutbox(this ModelBuilder modelBuilder)
    {
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
        return modelBuilder;
    }
}

internal class MassTransitEventBus : IEventBus
{
    private readonly IPublishEndpoint _publishEndpoint;

    public MassTransitEventBus(IPublishEndpoint publishEndpoint)
    {
        _publishEndpoint = publishEndpoint;
    }

    public async Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default)
        where T : IntegrationEvent
    {
        await _publishEndpoint.Publish(@event, cancellationToken);
    }
}
