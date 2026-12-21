using AuditService.Domain;
using AuditService.Endpoints;
using AuditService.Infrastructure;
using Auditing;
using CaseService.Endpoints;
using CaseService.Infrastructure;
using DocumentService.Endpoints;
using DocumentService.Infrastructure;
using EventBus;
using EventBus.Abstractions;
using FluentAssertions;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>
/// A service host wired exactly as production wires it (<c>AddEventBus&lt;TDbContext&gt;</c>, the real MassTransit EF outbox),
/// over SQLite, with the hosted services never started so no broker is needed. The outbox rows the handlers leave behind are
/// what the delivery service would later send, so asserting on them proves the events are stored atomically with the data.
/// </summary>
public sealed class OutboxHost<TContext> : IDisposable where TContext : DbContext
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ServiceProvider Provider { get; }

    public OutboxHost(string serviceName)
    {
        _connection.Open();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@localhost:1" })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<TContext>(options => options.UseSqlite(_connection));
        services.AddEventBus<TContext>(serviceName, configuration);
        services.AddAuditPublisher(serviceName);
        Provider = services.BuildServiceProvider(validateScopes: true);

        using var scope = Provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreated();
    }

    /// <summary>Runs one "request": a fresh DI scope, like the framework creates per HTTP call.</summary>
    public async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> request)
    {
        using var scope = Provider.CreateScope();
        return await request(scope.ServiceProvider);
    }

    /// <summary>The message types of every event waiting in the outbox, in the order they were staged.</summary>
    public Task<List<string>> OutboxMessageTypesAsync() => InScopeAsync(async services =>
    {
        var messages = await services.GetRequiredService<TContext>().Set<OutboxMessage>().OrderBy(m => m.SequenceNumber).ToListAsync();
        return messages.Select(m => m.MessageType).ToList();
    });

    public void Dispose()
    {
        Provider.Dispose();
        _connection.Dispose();
    }
}

public class OutboxWiringTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly UserContext Attorney = TestUsers.Create(Tenant, Roles.Attorney);

    private static async Task<HttpResponseSnapshot> CreateCaseAsync(OutboxHost<CaseDbContext> host, string number) =>
        await host.InScopeAsync(async services => await TestHttp.ExecuteAsync(await CaseEndpoints.CreateCaseAsync(
            new CaseEndpoints.CreateCaseRequest("Title", "Description", number, Guid.NewGuid(), Guid.NewGuid(), null),
            Attorney, TestHttp.NewContext(),
            services.GetRequiredService<CaseDbContext>(), services.GetRequiredService<IEventBus>(), services.GetRequiredService<IAuditPublisher>())));

    [Fact]
    public async Task A_created_case_and_its_events_are_stored_by_the_same_save()
    {
        using var host = new OutboxHost<CaseDbContext>("CaseService");

        (await CreateCaseAsync(host, "CASE-1")).StatusCode.Should().Be(201);

        var types = await host.OutboxMessageTypesAsync();
        types.Should().HaveCount(2);
        types.Should().ContainSingle(t => t.Contains("CaseCreatedIntegrationEvent"));
        types.Should().ContainSingle(t => t.Contains("AuditLogCreatedIntegrationEvent"));
        (await host.InScopeAsync(s => s.GetRequiredService<CaseDbContext>().Cases.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task A_request_that_is_rejected_before_saving_leaves_nothing_in_the_outbox()
    {
        using var host = new OutboxHost<CaseDbContext>("CaseService");
        await CreateCaseAsync(host, "CASE-1");
        var before = (await host.OutboxMessageTypesAsync()).Count;

        (await CreateCaseAsync(host, "CASE-1")).StatusCode.Should().Be(400);

        (await host.OutboxMessageTypesAsync()).Should().HaveCount(before);
    }

    [Fact]
    public async Task When_the_save_fails_neither_the_data_nor_the_events_are_stored()
    {
        using var host = new OutboxHost<DocumentDbContext>("DocumentService");
        var storage = new FakeDocumentStorage();

        // A null title violates the NOT NULL column, so the save fails after the handler has already staged its events.
        var upload = () => host.InScopeAsync(async services => await DocumentEndpoints.UploadDocumentAsync(
            Attorney, TestHttp.NewContext(), TestHttp.File("contract.pdf", "x"), title: null!, "Contract",
            services.GetRequiredService<DocumentDbContext>(), storage,
            services.GetRequiredService<IEventBus>(), services.GetRequiredService<IAuditPublisher>(), NullLoggerFactory.Instance));

        await upload.Should().ThrowAsync<DbUpdateException>();

        (await host.OutboxMessageTypesAsync()).Should().BeEmpty("an event for a change that never committed must never be sent");
        (await host.InScopeAsync(s => s.GetRequiredService<DocumentDbContext>().Documents.CountAsync())).Should().Be(0);
        storage.Blobs.Should().BeEmpty();
    }

    [Fact]
    public async Task A_successful_upload_stores_the_search_event_and_the_audit_event_with_the_document()
    {
        using var host = new OutboxHost<DocumentDbContext>("DocumentService");

        var response = await host.InScopeAsync(async services => await TestHttp.ExecuteAsync(await DocumentEndpoints.UploadDocumentAsync(
            Attorney, TestHttp.NewContext(), TestHttp.File("contract.pdf", "x"), "Master agreement", "Contract",
            services.GetRequiredService<DocumentDbContext>(), new FakeDocumentStorage(),
            services.GetRequiredService<IEventBus>(), services.GetRequiredService<IAuditPublisher>(), NullLoggerFactory.Instance)));

        response.StatusCode.Should().Be(200, response.Body);
        var types = await host.OutboxMessageTypesAsync();
        types.Should().ContainSingle(t => t.Contains("DocumentVersionUploadedIntegrationEvent"));
        types.Should().ContainSingle(t => t.Contains("AuditLogCreatedIntegrationEvent"));
    }

    [Fact]
    public async Task Publishing_without_saving_stores_nothing_which_is_why_every_handler_that_publishes_must_save()
    {
        using var host = new OutboxHost<CaseDbContext>("CaseService");

        await host.InScopeAsync(async services =>
        {
            await services.GetRequiredService<IAuditPublisher>().PublishAsync(
                TestHttp.NewContext(), new AuditEntry(Tenant, Guid.NewGuid(), "Case", "1", "View", "n"));
            return 0; // the request ends here without SaveChanges
        });

        (await host.OutboxMessageTypesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task The_audit_service_can_stage_its_own_events_in_the_same_context_as_the_immutable_audit_trail()
    {
        using var host = new OutboxHost<AuditDbContext>("AuditService");

        var response = await host.InScopeAsync(async services => await TestHttp.ExecuteAsync(await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest("csv", null, null, null, null),
            TestUsers.Create(Tenant, Roles.ComplianceOfficer), TestHttp.NewContext(),
            services.GetRequiredService<AuditDbContext>(), services.GetRequiredService<IAuditPublisher>())));

        response.StatusCode.Should().Be(200);
        (await host.OutboxMessageTypesAsync()).Should().ContainSingle(t => t.Contains("AuditLogCreatedIntegrationEvent"));
    }

    [Fact]
    public async Task Outbox_rows_may_be_updated_and_removed_but_audit_records_may_not()
    {
        using var host = new OutboxHost<AuditDbContext>("AuditService");
        await host.InScopeAsync(async services => await TestHttp.ExecuteAsync(await AuditEndpoints.ExportAuditLogsAsync(
            new AuditEndpoints.ExportRequest("csv", null, null, null, null),
            TestUsers.Create(Tenant, Roles.ComplianceOfficer), TestHttp.NewContext(),
            services.GetRequiredService<AuditDbContext>(), services.GetRequiredService<IAuditPublisher>())));

        // The delivery service updates and then deletes outbox rows by design: the append-only guard must not get in its way.
        await host.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AuditDbContext>();
            var message = await db.Set<OutboxMessage>().SingleAsync();
            message.EnqueueTime = DateTime.UtcNow;
            await db.SaveChangesAsync();
            db.Remove(message);
            await db.SaveChangesAsync();
            return 0;
        });

        // The audit trail itself stays append-only.
        await host.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AuditDbContext>();
            db.AuditLogs.Add(new AuditLog(Guid.NewGuid(), Tenant, Guid.NewGuid(), "Svc", "Case", "1", "Create", "", "", "ip", "ua", "c", "t", "Success", "h"));
            await db.SaveChangesAsync();
            return 0;
        });
        await host.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AuditDbContext>();
            var log = await db.AuditLogs.SingleAsync();

            log.Action = "Tampered";
            var update = () => db.SaveChangesAsync();
            await update.Should().ThrowAsync<InvalidOperationException>().WithMessage("*immutable*");

            db.ChangeTracker.Clear();
            db.Remove(await db.AuditLogs.SingleAsync());
            var delete = () => db.SaveChangesAsync();
            await delete.Should().ThrowAsync<InvalidOperationException>().WithMessage("*immutable*");
            return 0;
        });
    }
}
