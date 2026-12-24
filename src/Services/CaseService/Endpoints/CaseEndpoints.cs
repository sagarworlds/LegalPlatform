using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using CaseService.Domain;
using CaseService.Infrastructure;
using CaseService.Models;
using Auditing;
using EventBus.Abstractions;
using Contracts;
using ServiceDefaults.Security;

namespace CaseService.Endpoints;

public static class CaseEndpoints
{
    public static IEndpointRouteBuilder MapCaseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Tokens without an organization claim are rejected (403) before any handler runs, as are roles without access to
        // cases. Clients may read only the cases that are theirs (see CaseVisibility).
        var group = endpoints.MapGroup("/api/v1/cases").RequireAuthorization(Policies.StaffComplianceAndClients);

        group.MapPost("/", CreateCaseAsync).RequireAuthorization(Policies.StaffOnly);
        group.MapGet("/", ListCasesAsync);
        group.MapGet("/{id:guid}", GetCaseDetailsAsync);
        group.MapPost("/{id:guid}/notes", AddTimelineNoteAsync).RequireAuthorization(Policies.StaffOnly);

        return endpoints;
    }

    public record CreateCaseRequest(string Title, string Description, string CaseNumber, Guid ClientId, Guid AssignedLawyerId, DateTime? Deadline);

    internal static async Task<IResult> CreateCaseAsync(
        CreateCaseRequest request,
        UserContext user,
        HttpContext httpContext,
        CaseDbContext dbContext,
        IEventBus eventBus,
        IAuditPublisher audit)
    {
        var exists = await dbContext.Cases.AnyAsync(c => c.CaseNumber == request.CaseNumber && c.TenantId == user.TenantId);
        if (exists)
        {
            return Results.BadRequest(new { Message = $"Case number {request.CaseNumber} is already in use." });
        }

        var kase = new Case(
            Guid.NewGuid(),
            user.TenantId,
            request.Title,
            request.Description,
            request.CaseNumber,
            request.ClientId,
            request.AssignedLawyerId,
            request.Deadline
        );

        var timeline = new CaseTimeline(
            Guid.NewGuid(),
            kase.Id,
            eventDescription: "Case created and initialized.",
            createdBy: user.UserId.ToString()
        );

        kase.TimelineEntries.Add(timeline);

        dbContext.Cases.Add(kase);

        // Events go to the outbox and are written by the same SaveChanges as the case, so either all of them commit or none do.
        await eventBus.PublishAsync(new CaseCreatedIntegrationEvent
        {
            CaseId = kase.Id,
            TenantId = user.TenantId,
            Title = kase.Title,
            Description = kase.Description,
            CaseNumber = kase.CaseNumber,
            ClientId = kase.ClientId
        });
        await audit.PublishAsync(httpContext, AuditEntry.By(user,
            entityType: "Case", entityId: kase.Id.ToString(), action: "Create",
            newValues: $"Title: {kase.Title}, CaseNumber: {kase.CaseNumber}"));

        await dbContext.SaveChangesAsync();

        return Results.Created($"/api/v1/cases/{kase.Id}", CaseDetailResponse.From(kase));
    }

    internal static async Task<IResult> ListCasesAsync(
        UserContext user,
        CaseDbContext dbContext)
    {
        var cases = await dbContext.Cases
            .AsNoTracking()
            .VisibleTo(user)
            .OrderByDescending(c => c.StartDate)
            .ToListAsync();

        return Results.Ok(cases.Select(CaseSummaryResponse.From));
    }

    internal static async Task<IResult> GetCaseDetailsAsync(
        Guid id,
        UserContext user,
        CaseDbContext dbContext)
    {
        var kase = await dbContext.Cases
            .AsNoTracking()
            .VisibleTo(user)
            .Include(c => c.TimelineEntries)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (kase == null)
        {
            return Results.NotFound();
        }

        var response = CaseDetailResponse.From(kase);

        // The notes are the firm's working record: a client sees the case itself, not what staff wrote about it.
        return Results.Ok(user.SeesAllRecords() ? response : response with { TimelineEntries = [] });
    }

    public record AddNoteRequest(string EventDescription);

    internal static async Task<IResult> AddTimelineNoteAsync(
        Guid id,
        AddNoteRequest request,
        UserContext user,
        HttpContext httpContext,
        CaseDbContext dbContext,
        IAuditPublisher audit)
    {
        var caseExists = await dbContext.Cases.AnyAsync(c => c.Id == id && c.TenantId == user.TenantId);
        if (!caseExists)
        {
            return Results.NotFound();
        }

        var timeline = new CaseTimeline(
            Guid.NewGuid(),
            id,
            eventDescription: request.EventDescription,
            createdBy: user.UserId.ToString()
        );

        // Added through its own DbSet so the insert does not depend on loading and mutating the parent's collection.
        dbContext.CaseTimelines.Add(timeline);

        await audit.PublishAsync(httpContext, AuditEntry.By(user,
            entityType: "CaseTimeline", entityId: timeline.Id.ToString(), action: "AddNote",
            newValues: $"CaseId: {id}, Note: {request.EventDescription}"));

        await dbContext.SaveChangesAsync();

        return Results.Ok(TimelineEntryResponse.From(timeline));
    }
}
