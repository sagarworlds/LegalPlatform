using AuditService.Consumers;
using AuditService.Infrastructure;
using Contracts;
using EventBus;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReportingService.Consumers;
using ServiceEndpoints.Tests.Support;
using ReportingService.Infrastructure;
using UserService.Consumers;
using UserService.Infrastructure;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>
/// Runs real consumers on MassTransit's in-memory test harness over SQLite. Redelivery is simulated by publishing the same
/// event twice: the harness gives each publish a new message id, so only the consumers' own idempotency (not the broker-level
/// inbox) can keep the second one from being applied again.
/// </summary>
public sealed class ConsumerHost<TContext> : IAsyncDisposable where TContext : DbContext
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private ServiceProvider _provider = null!;
    private ITestHarness _harness = null!;

    public static async Task<ConsumerHost<TContext>> StartAsync(Action<IBusRegistrationConfigurator> consumers)
    {
        var host = new ConsumerHost<TContext>();
        host._connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<TContext>(options => options.UseSqlite(host._connection));
        services.AddMassTransitTestHarness(consumers);
        host._provider = services.BuildServiceProvider(validateScopes: true);

        using (var scope = host._provider.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreated();
        }

        host._harness = host._provider.GetRequiredService<ITestHarness>();
        await host._harness.Start();
        return host;
    }

    /// <summary>Publishes the message and waits until that message has been handled.</summary>
    public Task PublishAsync<T>(T message) where T : class => _harness.PublishAndWaitAsync(message);

    public async Task<TResult> QueryAsync<TResult>(Func<TContext, Task<TResult>> query)
    {
        using var scope = _provider.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<TContext>());
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }
}

public class AuditConsumerTests
{
    private static AuditLogCreatedIntegrationEvent NewEvent(DateTime? createdAt = null) => new()
    {
        TenantId = Guid.NewGuid(), UserId = Guid.NewGuid(), ServiceName = "CaseService", EntityType = "Case",
        EntityId = "1", Action = "Create", NewValues = "Title: x", IPAddress = "203.0.113.7", UserAgent = "ua",
        CorrelationId = "c", TraceId = "t", Outcome = "Success",
        CreationDate = createdAt ?? DateTime.UtcNow
    };

    [Fact]
    public async Task The_same_event_delivered_twice_is_recorded_once()
    {
        await using var host = await ConsumerHost<AuditDbContext>.StartAsync(x => x.AddConsumer<AuditLogCreatedConsumer>());
        var @event = NewEvent();

        await host.PublishAsync(@event);
        await host.PublishAsync(@event);

        var logs = await host.QueryAsync(db => db.AuditLogs.ToListAsync());
        logs.Should().ContainSingle().Which.Id.Should().Be(@event.Id);
    }

    [Fact]
    public async Task The_record_is_dated_when_the_action_happened_not_when_it_was_consumed()
    {
        await using var host = await ConsumerHost<AuditDbContext>.StartAsync(x => x.AddConsumer<AuditLogCreatedConsumer>());
        var happenedAt = new DateTime(2024, 3, 5, 10, 30, 15, DateTimeKind.Utc);

        await host.PublishAsync(NewEvent(happenedAt));

        var log = (await host.QueryAsync(db => db.AuditLogs.ToListAsync())).Single();
        log.Timestamp.Should().Be(happenedAt);
        log.Hash.Should().HaveLength(64, "the tamper-evidence hash is computed over the event's own time");
    }

    [Fact]
    public async Task Different_events_are_all_recorded()
    {
        await using var host = await ConsumerHost<AuditDbContext>.StartAsync(x => x.AddConsumer<AuditLogCreatedConsumer>());

        await host.PublishAsync(NewEvent());
        await host.PublishAsync(NewEvent());

        (await host.QueryAsync(db => db.AuditLogs.CountAsync())).Should().Be(2);
    }
}

public class UserProfileConsumerTests
{
    [Fact]
    public async Task A_redelivered_registration_does_not_create_a_second_profile_or_fail()
    {
        await using var host = await ConsumerHost<UserDbContext>.StartAsync(x => x.AddConsumer<UserRegisteredConsumer>());
        var userId = Guid.NewGuid();
        var @event = new UserRegisteredIntegrationEvent { UserId = userId, Email = "a@b.c", FirstName = "A", LastName = "B", OrganizationId = Guid.NewGuid() };

        await host.PublishAsync(@event);
        await host.PublishAsync(@event);
        // Same user announced again under a new event id (for example the producer retried after a timeout).
        await host.PublishAsync(@event with { Id = Guid.NewGuid() });

        var profiles = await host.QueryAsync(db => db.UserProfiles.ToListAsync());
        profiles.Should().ContainSingle().Which.Id.Should().Be(userId);
    }
}

public class ReportingConsumerTests
{
    [Fact]
    public async Task A_redelivered_event_is_counted_once()
    {
        await using var host = await ConsumerHost<ReportingDbContext>.StartAsync(x =>
        {
            x.AddConsumer<WorkflowStepAssignedConsumer>();
            x.AddConsumer<WorkflowCompletedConsumer>();
        });
        var tenant = Guid.NewGuid();
        var assigned = new WorkflowStepAssignedIntegrationEvent { TenantId = tenant, WorkflowInstanceId = Guid.NewGuid(), StepName = "s", AssignedRole = "Attorney" };
        var completed = new WorkflowCompletedIntegrationEvent { TenantId = tenant, WorkflowInstanceId = Guid.NewGuid(), Title = "t", Status = "Approved" };

        await host.PublishAsync(assigned);
        await host.PublishAsync(assigned);
        await host.PublishAsync(completed);
        await host.PublishAsync(completed);

        var metrics = await host.QueryAsync(db => db.MetricAggregates.ToListAsync());
        metrics.Select(m => m.MetricName).Should().BeEquivalentTo("WorkflowsAssigned", "WorkflowsCompleted");
    }

    [Fact]
    public async Task Distinct_events_each_count()
    {
        await using var host = await ConsumerHost<ReportingDbContext>.StartAsync(x => x.AddConsumer<WorkflowStepAssignedConsumer>());
        var tenant = Guid.NewGuid();

        await host.PublishAsync(new WorkflowStepAssignedIntegrationEvent { TenantId = tenant, WorkflowInstanceId = Guid.NewGuid(), StepName = "s" });
        await host.PublishAsync(new WorkflowStepAssignedIntegrationEvent { TenantId = tenant, WorkflowInstanceId = Guid.NewGuid(), StepName = "s" });

        (await host.QueryAsync(db => db.MetricAggregates.SumAsync(m => m.Value))).Should().Be(2);
    }
}

public record FlakyMessage(int Value);

public sealed class FlakyState
{
    public int Attempts;
    public int FailuresBeforeSuccess;
}

public sealed class FlakyConsumer : IConsumer<FlakyMessage>
{
    private readonly FlakyState _state;

    public FlakyConsumer(FlakyState state)
    {
        _state = state;
    }

    public Task Consume(ConsumeContext<FlakyMessage> context)
    {
        var attempt = Interlocked.Increment(ref _state.Attempts);
        if (attempt <= _state.FailuresBeforeSuccess)
        {
            throw new InvalidOperationException($"Simulated transient failure on attempt {attempt}.");
        }

        return Task.CompletedTask;
    }
}

public class RetryPolicyTests
{
    private const int RetryLimit = 3;

    private static async Task<(ServiceProvider Provider, ITestHarness Harness, FlakyState State)> StartAsync(int failuresBeforeSuccess)
    {
        var state = new FlakyState { FailuresBeforeSuccess = failuresBeforeSuccess };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(state);
        services.AddMassTransitTestHarness(x =>
        {
            x.AddConsumer<FlakyConsumer>();
            // The production policy with the waits shortened so the test does not sit through the real back-off.
            x.AddConfigureEndpointsCallback((_, _, endpoint) => EventBusDefaults.ConfigureRetry(
                endpoint, RetryLimit, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(1)));
        });

        var provider = services.BuildServiceProvider(validateScopes: true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        return (provider, harness, state);
    }

    [Fact]
    public async Task A_transient_failure_is_retried_until_it_succeeds()
    {
        var (provider, harness, state) = await StartAsync(failuresBeforeSuccess: 2);
        await using var _ = provider;

        await harness.PublishAndWaitAsync(new FlakyMessage(1));

        state.Attempts.Should().Be(3, "two failures, then the successful third attempt");
    }

    [Fact]
    public async Task A_message_that_keeps_failing_is_retried_the_limit_then_faulted_instead_of_looping_forever()
    {
        var (provider, harness, state) = await StartAsync(failuresBeforeSuccess: int.MaxValue);
        await using var _ = provider;

        await harness.Bus.Publish(new FlakyMessage(1));

        (await harness.Published.Any<Fault<FlakyMessage>>()).Should().BeTrue("the exhausted message is faulted, which moves it to the error queue");
        state.Attempts.Should().Be(RetryLimit + 1, "the first attempt plus the configured retries");
    }

    [Fact]
    public async Task A_message_that_succeeds_is_not_retried()
    {
        var (provider, harness, state) = await StartAsync(failuresBeforeSuccess: 0);
        await using var _ = provider;

        await harness.PublishAndWaitAsync(new FlakyMessage(1));

        state.Attempts.Should().Be(1);
    }
}

public class EventBusDefaultsTests
{
    [Fact]
    public void Production_retries_a_bounded_number_of_times_with_a_capped_back_off()
    {
        EventBusDefaults.RetryLimit.Should().BeInRange(3, 10);
        EventBusDefaults.MinRetryInterval.Should().BeLessThan(TimeSpan.FromSeconds(5));
        EventBusDefaults.MaxRetryInterval.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(5)).And.BeLessThanOrEqualTo(TimeSpan.FromMinutes(5));
    }
}
