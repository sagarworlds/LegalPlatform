using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SharedKernel.Domain;

namespace AuditService.Domain;

public class AuditLog : Entity<Guid>
{
    public DateTime Timestamp { get; set; } = TruncateToMicroseconds(DateTime.UtcNow);
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string OldValues { get; set; } = string.Empty;
    public string NewValues { get; set; } = string.Empty;
    public string IPAddress { get; set; } = string.Empty;
    public string UserAgent { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string TraceId { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
    public Guid? SourceEventId { get; set; }

    [NotMapped]
    public bool IsHashValid => string.Equals(Hash, ComputeCanonicalHash(this), StringComparison.OrdinalIgnoreCase);

    public AuditLog(
        Guid id,
        Guid tenantId,
        Guid userId,
        string serviceName,
        string entityType,
        string entityId,
        string action,
        string oldValues,
        string newValues,
        string ipAddress,
        string userAgent,
        string correlationId,
        string traceId,
        string outcome,
        string hash,
        Guid? sourceEventId = null) : base(id)
    {
        TenantId = tenantId;
        UserId = userId;
        ServiceName = serviceName;
        EntityType = entityType;
        EntityId = entityId;
        Action = action;
        OldValues = oldValues;
        NewValues = newValues;
        IPAddress = ipAddress;
        UserAgent = userAgent;
        CorrelationId = correlationId;
        TraceId = traceId;
        Outcome = outcome;
        Hash = hash;
        SourceEventId = sourceEventId;
        Timestamp = TruncateToMicroseconds(DateTime.UtcNow);
    }

#pragma warning disable CS8618
    protected AuditLog() { }
#pragma warning restore CS8618

    public static DateTime TruncateToMicroseconds(DateTime ts)
    {
        var utc = ts.Kind == DateTimeKind.Utc
            ? ts
            : ts.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(ts, DateTimeKind.Utc)
                : ts.ToUniversalTime();

        return DateTime.SpecifyKind(new DateTime(utc.Ticks - (utc.Ticks % 10), DateTimeKind.Utc), DateTimeKind.Utc);
    }

    public static string ComputeCanonicalHash(AuditLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        var canonicalPayload = JsonSerializer.Serialize(new
        {
            log.Id,
            Timestamp = log.Timestamp.ToString("O"),
            log.TenantId,
            log.UserId,
            log.ServiceName,
            log.EntityType,
            log.EntityId,
            log.Action,
            log.OldValues,
            log.NewValues,
            log.IPAddress,
            log.UserAgent,
            log.CorrelationId,
            log.TraceId,
            log.Outcome
        });

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalPayload));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
