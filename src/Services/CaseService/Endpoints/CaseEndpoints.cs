using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CaseService.Domain;
using CaseService.Infrastructure;
using Contracts;
using EventBus.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CaseService.Endpoints;

public static class CaseEndpoints
{
    public static IEndpointRouteBuilder MapCaseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/cases").RequireAuthorization();

        group.MapPost("/", CreateCaseAsync);
        group.MapGet("/", ListCasesAsync);
        group.MapGet("/{id:guid}", GetCaseDetailsAsync);
        group.MapPost("/{id:guid}/notes", AddTimelineNoteAsync);

        return endpoints;
    }

    public record CreateCaseRequest(string Title, string Description, string CaseNumber, Guid ClientId, Guid AssignedLawyerId, DateTime? Deadline);
    public record AddNoteRequest(string EventDescription);

    public record CaseTimelineResponse(
        Guid Id,
        Guid CaseId,
        string EventDescription,
        string CreatedBy,
        DateTime CreatedAt);

    public record CaseResponse(
        Guid Id,
        Guid TenantId,
        string Title,
        string Description,
        string CaseNumber,
        Guid ClientId,
        Guid AssignedLawyerId,
        string Status,
        DateTime StartDate,
        DateTime? Deadline,
        IReadOnlyList<CaseTimelineResponse> TimelineEntries);

    private static async Task<IResult> CreateCaseAsync(
        CreateCaseRequest request,
        HttpContext httpContext,
        CaseDbContext dbContext,
        IEventBus eventBus)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        if (string.IsNullOrWhiteSpace(request.Title)
            || string.IsNullOrWhiteSpace(request.Description)
            || string.IsNullOrWhiteSpace(request.CaseNumber)
            || request.ClientId == Guid.Empty
            || request.AssignedLawyerId == Guid.Empty)
        {
            return Results.BadRequest(new { Message = "Title, Description, CaseNumber, ClientId, and AssignedLawyerId are required." });
        }

        var title = request.Title.Trim();
        var description = request.Description.Trim();
        var caseNumber = request.CaseNumber.Trim();

        var exists = await dbContext.Cases.AnyAsync(c => c.CaseNumber == caseNumber && c.TenantId == tenantId);
        if (exists)
        {
            return Results.Conflict(new { Message = $"Case number {caseNumber} is already in use." });
        }

        DateTime? normalizedDeadline = request.Deadline.HasValue
            ? request.Deadline.Value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(request.Deadline.Value, DateTimeKind.Utc)
                : request.Deadline.Value.ToUniversalTime()
            : null;

        var kase = new Case(
            Guid.NewGuid(),
            tenantId,
            title,
            description,
            caseNumber,
            request.ClientId,
            request.AssignedLawyerId,
            normalizedDeadline
        );

        var timeline = new CaseTimeline(
            Guid.NewGuid(),
            kase.Id,
            eventDescription: "Case created and initialized.",
            createdBy: userId.ToString()
        );

        kase.TimelineEntries.Add(timeline);

        dbContext.Cases.Add(kase);
        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { Message = $"Case number {caseNumber} is already in use." });
        }

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "Case",
            entityId: kase.Id.ToString(),
            action: "Create",
            newValues: $"Title: {kase.Title}, CaseNumber: {kase.CaseNumber}");

        return Results.Created($"/api/v1/cases/{kase.Id}", ToCaseResponse(kase));
    }

    private static async Task<IResult> ListCasesAsync(
        HttpContext httpContext,
        CaseDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var cases = await dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.StartDate)
            .Select(c => new CaseResponse(
                c.Id,
                c.TenantId,
                c.Title,
                c.Description,
                c.CaseNumber,
                c.ClientId,
                c.AssignedLawyerId,
                c.Status,
                c.StartDate,
                c.Deadline,
                c.TimelineEntries
                    .OrderBy(t => t.CreatedAt)
                    .Select(t => new CaseTimelineResponse(
                        t.Id,
                        t.CaseId,
                        t.EventDescription,
                        t.CreatedBy,
                        t.CreatedAt))
                    .ToList()))
            .ToListAsync();

        return Results.Ok(cases);
    }

    private static async Task<IResult> GetCaseDetailsAsync(
        Guid id,
        HttpContext httpContext,
        CaseDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var kase = await dbContext.Cases
            .AsNoTracking()
            .Where(c => c.Id == id && c.TenantId == tenantId)
            .Select(c => new CaseResponse(
                c.Id,
                c.TenantId,
                c.Title,
                c.Description,
                c.CaseNumber,
                c.ClientId,
                c.AssignedLawyerId,
                c.Status,
                c.StartDate,
                c.Deadline,
                c.TimelineEntries
                    .OrderBy(t => t.CreatedAt)
                    .Select(t => new CaseTimelineResponse(
                        t.Id,
                        t.CaseId,
                        t.EventDescription,
                        t.CreatedBy,
                        t.CreatedAt))
                    .ToList()))
            .FirstOrDefaultAsync();

        if (kase == null)
        {
            return Results.NotFound();
        }

        return Results.Ok(kase);
    }

    private static async Task<IResult> AddTimelineNoteAsync(
        Guid id,
        AddNoteRequest request,
        HttpContext httpContext,
        CaseDbContext dbContext,
        IEventBus eventBus)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        if (string.IsNullOrWhiteSpace(request.EventDescription))
        {
            return Results.BadRequest(new { Message = "EventDescription is required." });
        }

        var kase = await dbContext.Cases
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId);

        if (kase == null)
        {
            return Results.NotFound();
        }

        var eventDescription = request.EventDescription.Trim();
        var timeline = new CaseTimeline(
            Guid.NewGuid(),
            kase.Id,
            eventDescription: eventDescription,
            createdBy: userId.ToString()
        );

        dbContext.CaseTimelines.Add(timeline);
        await dbContext.SaveChangesAsync();

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "CaseTimeline",
            entityId: timeline.Id.ToString(),
            action: "AddNote",
            newValues: $"CaseId: {id}, Note: {eventDescription}");

        return Results.Ok(ToTimelineResponse(timeline));
    }

    private static IResult? TryGetUserContextOrError(HttpContext httpContext, out Guid userId, out Guid tenantId)
    {
        if (httpContext.TryGetUserContext(out userId, out tenantId))
        {
            return null;
        }

        return httpContext.TryGetUserId(out _) ? Results.Forbid() : Results.Unauthorized();
    }

    private static CaseResponse ToCaseResponse(Case kase)
    {
        return new CaseResponse(
            kase.Id,
            kase.TenantId,
            kase.Title,
            kase.Description,
            kase.CaseNumber,
            kase.ClientId,
            kase.AssignedLawyerId,
            kase.Status,
            kase.StartDate,
            kase.Deadline,
            kase.TimelineEntries
                .OrderBy(t => t.CreatedAt)
                .Select(ToTimelineResponse)
                .ToList());
    }

    private static CaseTimelineResponse ToTimelineResponse(CaseTimeline timeline)
    {
        return new CaseTimelineResponse(
            timeline.Id,
            timeline.CaseId,
            timeline.EventDescription,
            timeline.CreatedBy,
            timeline.CreatedAt);
    }

    private static Task PublishAuditLogAsync(
        IEventBus eventBus,
        HttpContext httpContext,
        Guid tenantId,
        Guid userId,
        string entityType,
        string entityId,
        string action,
        string newValues)
    {
        return eventBus.PublishAsync(new AuditLogCreatedIntegrationEvent
        {
            TenantId = tenantId,
            UserId = userId,
            ServiceName = "CaseService",
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            OldValues = string.Empty,
            NewValues = newValues,
            IPAddress = httpContext.GetClientIpAddress(),
            UserAgent = httpContext.Request.Headers["User-Agent"].ToString() ?? "Unknown",
            CorrelationId = httpContext.TraceIdentifier,
            TraceId = httpContext.TraceIdentifier,
            Outcome = "Success"
        });
    }
}
