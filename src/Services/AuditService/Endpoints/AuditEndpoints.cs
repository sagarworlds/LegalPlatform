using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AuditService.Domain;
using AuditService.Infrastructure;
using Contracts;
using EventBus.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AuditService.Endpoints;

public static class AuditEndpoints
{
    private const int MaxExportRows = 10000;

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/audit").RequireAuthorization();

        group.MapGet("/", QueryAuditLogsAsync);
        group.MapPost("/export", ExportAuditLogsAsync);

        return endpoints;
    }

    public record ExportRequest(string? Format, string? Action, string? EntityType, string? EntityId, Guid? UserIdFilter);

    public record AuditLogDto(
        Guid Id,
        DateTime Timestamp,
        Guid TenantId,
        Guid UserId,
        string ServiceName,
        string EntityType,
        string EntityId,
        string Action,
        string OldValues,
        string NewValues,
        string IpAddress,
        string UserAgent,
        string CorrelationId,
        string TraceId,
        string Outcome,
        string Hash,
        bool HashVerified);

    private static async Task<IResult> QueryAuditLogsAsync(
        HttpContext httpContext,
        AuditDbContext dbContext,
        string? action,
        string? entityType,
        string? entityId,
        Guid? userIdFilter,
        int page = 1,
        int pageSize = 100)
    {
        if (!TryGetAuditSecurityContext(httpContext, out _, out var tenantId, out var isSystemAdmin, out var error))
        {
            return error!;
        }

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 500);

        var logs = await BuildFilteredQuery(dbContext, isSystemAdmin, tenantId, action, entityType, entityId, userIdFilter)
            .OrderByDescending(a => a.Timestamp)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync();

        return Results.Ok(logs.Select(ToDto).ToList());
    }

    private static async Task<IResult> ExportAuditLogsAsync(
        ExportRequest? request,
        HttpContext httpContext,
        AuditDbContext dbContext,
        IEventBus eventBus)
    {
        if (!TryGetAuditSecurityContext(httpContext, out var userId, out var tenantId, out var isSystemAdmin, out var error))
        {
            return error!;
        }

        if (request is null)
        {
            return Results.BadRequest(new { Message = "Export request is required." });
        }

        var format = string.IsNullOrWhiteSpace(request.Format)
            ? "csv"
            : request.Format.Trim().ToLowerInvariant();

        if (format != "csv" && format != "json")
        {
            return Results.BadRequest(new { Message = "Unsupported export format. Supported formats: csv, json." });
        }

        var logs = await BuildFilteredQuery(
                dbContext,
                isSystemAdmin,
                tenantId,
                request.Action,
                request.EntityType,
                request.EntityId,
                request.UserIdFilter)
            .OrderByDescending(a => a.Timestamp)
            .Take(MaxExportRows)
            .ToListAsync();

        var userAgent = httpContext.Request.Headers.UserAgent.ToString();
        await eventBus.PublishAsync(new AuditLogCreatedIntegrationEvent
        {
            TenantId = tenantId,
            UserId = userId,
            ServiceName = "AuditService",
            EntityType = "AuditLog",
            EntityId = "All",
            Action = "Export",
            OldValues = string.Empty,
            NewValues = $"Format: {format}, Count: {logs.Count}",
            IPAddress = httpContext.GetClientIpAddress(),
            UserAgent = string.IsNullOrWhiteSpace(userAgent) ? "Unknown" : userAgent,
            CorrelationId = httpContext.TraceIdentifier,
            TraceId = httpContext.TraceIdentifier,
            Outcome = "Success"
        });

        if (format == "json")
        {
            return Results.Json(logs.Select(ToDto).ToList());
        }

        var csv = BuildCsvExport(logs);
        return Results.Text(csv, "text/csv");
    }

    private static bool TryGetAuditSecurityContext(
        HttpContext httpContext,
        out Guid userId,
        out Guid tenantId,
        out bool isSystemAdmin,
        out IResult? errorResult)
    {
        tenantId = Guid.Empty;
        isSystemAdmin = false;

        if (!httpContext.TryGetUserId(out userId))
        {
            errorResult = Results.Unauthorized();
            return false;
        }

        if (!httpContext.User.HasAnyRole(PlatformRoles.AuditAllowed))
        {
            errorResult = Results.Forbid();
            return false;
        }

        isSystemAdmin = httpContext.User.HasAnyRole(PlatformRoles.SystemAdmin);
        var hasTenant = httpContext.TryGetTenantId(out tenantId);
        if (!isSystemAdmin && !hasTenant)
        {
            errorResult = Results.Forbid();
            return false;
        }

        errorResult = null;
        return true;
    }

    private static IQueryable<AuditLog> BuildFilteredQuery(
        AuditDbContext dbContext,
        bool isSystemAdmin,
        Guid tenantId,
        string? action,
        string? entityType,
        string? entityId,
        Guid? userIdFilter)
    {
        var query = dbContext.AuditLogs.AsNoTracking().AsQueryable();

        if (!isSystemAdmin)
        {
            query = query.Where(a => a.TenantId == tenantId);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var trimmedAction = action.Trim();
            query = query.Where(a => a.Action == trimmedAction);
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var trimmedEntityType = entityType.Trim();
            query = query.Where(a => a.EntityType == trimmedEntityType);
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var trimmedEntityId = entityId.Trim();
            query = query.Where(a => a.EntityId == trimmedEntityId);
        }

        if (userIdFilter.HasValue && userIdFilter.Value != Guid.Empty)
        {
            query = query.Where(a => a.UserId == userIdFilter.Value);
        }

        return query;
    }

    private static AuditLogDto ToDto(AuditLog log)
    {
        return new AuditLogDto(
            log.Id,
            log.Timestamp,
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
            log.Outcome,
            log.Hash,
            log.IsHashValid);
    }

    private static string BuildCsvExport(IReadOnlyList<AuditLog> logs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,Timestamp,TenantId,UserId,ServiceName,EntityType,EntityId,Action,Outcome,IpAddress,CorrelationId,TraceId,OldValues,NewValues,UserAgent,Hash,HashVerified");

        foreach (var log in logs)
        {
            sb.Append(EscapeCsvField(log.Id.ToString())).Append(',');
            sb.Append(EscapeCsvField(log.Timestamp.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsvField(log.TenantId.ToString())).Append(',');
            sb.Append(EscapeCsvField(log.UserId.ToString())).Append(',');
            sb.Append(EscapeCsvField(log.ServiceName)).Append(',');
            sb.Append(EscapeCsvField(log.EntityType)).Append(',');
            sb.Append(EscapeCsvField(log.EntityId)).Append(',');
            sb.Append(EscapeCsvField(log.Action)).Append(',');
            sb.Append(EscapeCsvField(log.Outcome)).Append(',');
            sb.Append(EscapeCsvField(log.IPAddress)).Append(',');
            sb.Append(EscapeCsvField(log.CorrelationId)).Append(',');
            sb.Append(EscapeCsvField(log.TraceId)).Append(',');
            sb.Append(EscapeCsvField(log.OldValues)).Append(',');
            sb.Append(EscapeCsvField(log.NewValues)).Append(',');
            sb.Append(EscapeCsvField(log.UserAgent)).Append(',');
            sb.Append(EscapeCsvField(log.Hash)).Append(',');
            sb.AppendLine(log.IsHashValid ? "true" : "false");
        }

        return sb.ToString();
    }

    private static string EscapeCsvField(string? value)
    {
        var raw = value ?? string.Empty;
        if (raw.Length > 0 && (raw[0] == '=' || raw[0] == '+' || raw[0] == '-' || raw[0] == '@' || raw[0] == '\t' || raw[0] == '\r'))
        {
            raw = "'" + raw;
        }

        if (raw.Contains('"') || raw.Contains(',') || raw.Contains('\n') || raw.Contains('\r'))
        {
            return $"\"{raw.Replace("\"", "\"\"")}\"";
        }

        return raw;
    }
}
