using System;
using System.Threading.Tasks;
using AuditService.Domain;
using AuditService.Infrastructure;
using Contracts;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AuditService.Consumers;

public class AuditLogCreatedConsumer : IConsumer<AuditLogCreatedIntegrationEvent>
{
    private readonly AuditDbContext _dbContext;

    public AuditLogCreatedConsumer(AuditDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task Consume(ConsumeContext<AuditLogCreatedIntegrationEvent> context)
    {
        var @event = context.Message;
        var eventId = context.MessageId ?? @event.Id;

        var alreadyExists = await _dbContext.AuditLogs
            .AsNoTracking()
            .AnyAsync(a => a.SourceEventId == eventId, context.CancellationToken);

        if (alreadyExists)
        {
            return;
        }

        var log = new AuditLog(
            Guid.NewGuid(),
            @event.TenantId,
            @event.UserId,
            @event.ServiceName ?? string.Empty,
            @event.EntityType ?? string.Empty,
            @event.EntityId ?? string.Empty,
            @event.Action ?? string.Empty,
            @event.OldValues ?? string.Empty,
            @event.NewValues ?? string.Empty,
            @event.IPAddress ?? string.Empty,
            @event.UserAgent ?? string.Empty,
            @event.CorrelationId ?? string.Empty,
            @event.TraceId ?? string.Empty,
            @event.Outcome ?? string.Empty,
            hash: string.Empty,
            sourceEventId: eventId
        );

        log.Hash = AuditLog.ComputeCanonicalHash(log);

        _dbContext.AuditLogs.Add(log);

        try
        {
            await _dbContext.SaveChangesAsync(context.CancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _dbContext.Entry(log).State = EntityState.Detached;
        }
    }
}
