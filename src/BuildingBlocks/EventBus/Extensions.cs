using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using EventBus.Abstractions;
using EventBus.Events;

namespace EventBus;

public static class Extensions
{
    /// <param name="endpointPrefix">
    /// Per-service queue prefix, e.g. "search". Required because consumer class names are not
    /// unique across services — Search, Reporting and Notification each declare a
    /// WorkflowStepAssignedConsumer. The endpoint name formatter derives the queue name from the
    /// consumer type, so without a distinct prefix all three bind the same queue and become
    /// competing consumers, delivering each event to only one of them.
    /// </param>
    public static IServiceCollection AddEventBus(this IServiceCollection services, IConfiguration configuration, string endpointPrefix, Action<IBusRegistrationConfigurator>? configureConsumers = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointPrefix);

        services.AddScoped<IEventBus, MassTransitEventBus>();

        services.AddMassTransit(x =>
        {
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(endpointPrefix, includeNamespace: false));

            configureConsumers?.Invoke(x);

            x.UsingRabbitMq((context, cfg) =>
            {
                var rabbitUri = configuration.GetConnectionString("rabbitmq");
                if (!string.IsNullOrEmpty(rabbitUri))
                {
                    cfg.Host(new Uri(rabbitUri));
                }
                else
                {
                    var environment = configuration["ASPNETCORE_ENVIRONMENT"]
                        ?? configuration["DOTNET_ENVIRONMENT"]
                        ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                        ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");

                    if (!string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            "Missing connection string 'rabbitmq'. Configure ConnectionStrings__rabbitmq outside Development.");
                    }

                    cfg.Host("localhost", "/", h =>
                    {
                        h.Username("guest");
                        h.Password("guest");
                    });
                }

                cfg.UseMessageRetry(r => r.Exponential(
                    retryLimit: 3,
                    minInterval: TimeSpan.FromSeconds(1),
                    maxInterval: TimeSpan.FromSeconds(10),
                    intervalDelta: TimeSpan.FromSeconds(2)));

                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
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
        ArgumentNullException.ThrowIfNull(@event);
        await _publishEndpoint.Publish(@event, @event.GetType(), cancellationToken);
    }
}
