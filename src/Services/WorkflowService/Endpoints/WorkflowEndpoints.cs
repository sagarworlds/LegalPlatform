using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Contracts;
using EventBus.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using WorkflowService.Domain;
using WorkflowService.Infrastructure;

namespace WorkflowService.Endpoints;

public static class WorkflowEndpoints
{
    public static IEndpointRouteBuilder MapWorkflowEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/workflows").RequireAuthorization();

        group.MapPost("/templates", CreateTemplateAsync);
        group.MapGet("/templates", GetTemplatesAsync);
        group.MapPost("/instances", StartWorkflowInstanceAsync);
        group.MapGet("/instances/{id:guid}", GetWorkflowInstanceDetailsAsync);
        group.MapPost("/instances/{id:guid}/approve", ApproveStepAsync);
        group.MapPost("/instances/{id:guid}/reject", RejectWorkflowAsync);

        return endpoints;
    }

    public record StepDefinitionRequest(string StepName, string AssignedRole, int DueInDays, bool IsRequired);
    public record CreateTemplateRequest(string Name, string Description, List<StepDefinitionRequest> Steps);
    public record StartWorkflowRequest(Guid TemplateId, string EntityType, Guid EntityId);
    public record StepActionRequest(string? Comments);

    public record WorkflowStepDto(
        Guid StepId,
        Guid WorkflowTemplateId,
        int StepOrder,
        string StepName,
        string AssignedRole,
        int DueInDays,
        bool IsRequired);

    public record WorkflowTemplateDto(
        Guid Id,
        Guid TenantId,
        string Name,
        string Description,
        bool IsActive,
        int Version,
        IReadOnlyList<WorkflowStepDto> Steps);

    public record WorkflowHistoryDto(
        Guid HistoryId,
        Guid WorkflowInstanceId,
        Guid StepId,
        string Action,
        Guid UserId,
        string Comments,
        DateTime ActionDate);

    public record WorkflowInstanceDto(
        Guid Id,
        Guid TenantId,
        Guid WorkflowTemplateId,
        WorkflowTemplateDto? WorkflowTemplate,
        string EntityType,
        Guid EntityId,
        int CurrentStepOrder,
        string Status,
        Guid ConcurrencyStamp,
        IReadOnlyList<WorkflowHistoryDto> HistoryEntries);

    private static async Task<IResult> CreateTemplateAsync(
        CreateTemplateRequest? request,
        HttpContext httpContext,
        WorkflowDbContext dbContext,
        IEventBus eventBus)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        if (!httpContext.User.HasAnyRole(PlatformRoles.AdminRoles))
        {
            return Results.Forbid();
        }

        if (request is null
            || string.IsNullOrWhiteSpace(request.Name)
            || string.IsNullOrWhiteSpace(request.Description)
            || request.Steps is null
            || request.Steps.Count == 0
            || request.Steps.Any(s =>
                s is null
                || string.IsNullOrWhiteSpace(s.StepName)
                || string.IsNullOrWhiteSpace(s.AssignedRole)
                || s.DueInDays <= 0))
        {
            return Results.BadRequest(new
            {
                Message = "Template name, description, and at least one step with valid StepName, AssignedRole, and DueInDays > 0 are required."
            });
        }

        var template = new WorkflowTemplate(
            Guid.NewGuid(),
            tenantId,
            request.Name.Trim(),
            request.Description.Trim());

        var order = 1;
        foreach (var stepReq in request.Steps)
        {
            var step = new WorkflowStep(
                Guid.NewGuid(),
                template.Id,
                order++,
                stepReq.StepName.Trim(),
                stepReq.AssignedRole.Trim(),
                stepReq.DueInDays,
                stepReq.IsRequired);
            template.Steps.Add(step);
        }

        dbContext.Templates.Add(template);
        await dbContext.SaveChangesAsync();

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "WorkflowTemplate",
            entityId: template.Id.ToString(),
            action: "Create",
            oldValues: string.Empty,
            newValues: $"Name: {template.Name}, Steps: {template.Steps.Count}");

        return Results.Created($"/api/v1/workflows/templates/{template.Id}", ToTemplateDto(template));
    }

    private static async Task<IResult> GetTemplatesAsync(
        HttpContext httpContext,
        WorkflowDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var templates = await dbContext.Templates
            .AsNoTracking()
            .Include(t => t.Steps)
            .Where(t => t.TenantId == tenantId)
            .ToListAsync();

        return Results.Ok(templates.Select(ToTemplateDto).ToList());
    }

    private static async Task<IResult> StartWorkflowInstanceAsync(
        StartWorkflowRequest? request,
        HttpContext httpContext,
        WorkflowDbContext dbContext,
        IEventBus eventBus)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        if (request is null
            || request.TemplateId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.EntityType)
            || request.EntityId == Guid.Empty)
        {
            return Results.BadRequest(new { Message = "Valid TemplateId, EntityType, and EntityId are required." });
        }

        var template = await dbContext.Templates
            .Include(t => t.Steps)
            .FirstOrDefaultAsync(t => t.Id == request.TemplateId && t.TenantId == tenantId);

        if (template == null || !template.IsActive)
        {
            return Results.BadRequest(new { Message = "Invalid or inactive workflow template." });
        }

        if (!template.Steps.Any())
        {
            return Results.BadRequest(new { Message = "Cannot start workflow: template has no steps defined." });
        }

        var entityType = request.EntityType.Trim();
        var instance = new WorkflowInstance(Guid.NewGuid(), tenantId, template.Id, entityType, request.EntityId);

        var firstStep = template.Steps.OrderBy(s => s.StepOrder).First();

        var history = new WorkflowHistory(
            Guid.NewGuid(),
            instance.Id,
            firstStep.StepId,
            action: "Start",
            userId: userId,
            comments: "Workflow initialized.");
        instance.HistoryEntries.Add(history);

        dbContext.Instances.Add(instance);
        await dbContext.SaveChangesAsync();

        await eventBus.PublishAsync(new WorkflowStepAssignedIntegrationEvent
        {
            WorkflowInstanceId = instance.Id,
            StepId = firstStep.StepId,
            StepName = firstStep.StepName,
            AssignedRole = firstStep.AssignedRole,
            TenantId = tenantId,
            EntityType = entityType,
            EntityId = request.EntityId
        });

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "WorkflowInstance",
            entityId: instance.Id.ToString(),
            action: "Start",
            oldValues: string.Empty,
            newValues: $"TemplateId: {template.Id}, EntityType: {entityType}, EntityId: {request.EntityId}");

        return Results.Created($"/api/v1/workflows/instances/{instance.Id}", ToInstanceDto(instance, template));
    }

    private static async Task<IResult> GetWorkflowInstanceDetailsAsync(
        Guid id,
        HttpContext httpContext,
        WorkflowDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var instance = await dbContext.Instances
            .AsNoTracking()
            .Include(i => i.WorkflowTemplate)
                .ThenInclude(t => t.Steps)
            .Include(i => i.HistoryEntries)
            .FirstOrDefaultAsync(i => i.Id == id && i.TenantId == tenantId);

        if (instance == null)
        {
            return Results.NotFound();
        }

        return Results.Ok(ToInstanceDto(instance));
    }

    private static async Task<IResult> ApproveStepAsync(
        Guid id,
        StepActionRequest? request,
        HttpContext httpContext,
        WorkflowDbContext dbContext,
        IEventBus eventBus)
    {
        var loaded = await TryLoadAuthorizedPendingStepAsync(id, request, httpContext, dbContext);
        if (loaded.Error is not null)
        {
            return loaded.Error;
        }

        var instance = loaded.Instance!;
        var currentStep = loaded.CurrentStep!;
        var userId = loaded.UserId;
        var tenantId = loaded.TenantId;
        var comments = request!.Comments ?? string.Empty;

        var history = new WorkflowHistory(
            Guid.NewGuid(),
            instance.Id,
            currentStep.StepId,
            action: "Approve",
            userId: userId,
            comments: comments);
        instance.HistoryEntries.Add(history);

        var nextStep = instance.WorkflowTemplate.Steps
            .OrderBy(s => s.StepOrder)
            .FirstOrDefault(s => s.StepOrder > instance.CurrentStepOrder);

        var previousStepOrder = instance.CurrentStepOrder;
        if (nextStep != null)
        {
            instance.CurrentStepOrder = nextStep.StepOrder;
        }
        else
        {
            instance.Status = "Approved";
        }

        instance.ConcurrencyStamp = Guid.NewGuid();

        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new { Message = "Workflow state was modified concurrently. Please refresh and retry." });
        }

        if (nextStep != null)
        {
            await eventBus.PublishAsync(new WorkflowStepAssignedIntegrationEvent
            {
                WorkflowInstanceId = instance.Id,
                StepId = nextStep.StepId,
                StepName = nextStep.StepName,
                AssignedRole = nextStep.AssignedRole,
                TenantId = tenantId,
                EntityType = instance.EntityType,
                EntityId = instance.EntityId
            });
        }
        else
        {
            await eventBus.PublishAsync(new WorkflowCompletedIntegrationEvent
            {
                WorkflowInstanceId = instance.Id,
                Title = instance.WorkflowTemplate.Name,
                Status = "Approved",
                TenantId = tenantId,
                EntityType = instance.EntityType,
                EntityId = instance.EntityId
            });
        }

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "WorkflowInstance",
            entityId: instance.Id.ToString(),
            action: "Approve",
            oldValues: $"StepOrder: {previousStepOrder}, Status: Pending",
            newValues: $"StepOrder: {instance.CurrentStepOrder}, Status: {instance.Status}");

        return Results.Ok(ToInstanceDto(instance));
    }

    private static async Task<IResult> RejectWorkflowAsync(
        Guid id,
        StepActionRequest? request,
        HttpContext httpContext,
        WorkflowDbContext dbContext,
        IEventBus eventBus)
    {
        var loaded = await TryLoadAuthorizedPendingStepAsync(id, request, httpContext, dbContext);
        if (loaded.Error is not null)
        {
            return loaded.Error;
        }

        var instance = loaded.Instance!;
        var currentStep = loaded.CurrentStep!;
        var userId = loaded.UserId;
        var tenantId = loaded.TenantId;
        var comments = request!.Comments ?? string.Empty;

        var history = new WorkflowHistory(
            Guid.NewGuid(),
            instance.Id,
            currentStep.StepId,
            action: "Reject",
            userId: userId,
            comments: comments);
        instance.HistoryEntries.Add(history);

        instance.Status = "Rejected";
        instance.ConcurrencyStamp = Guid.NewGuid();

        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new { Message = "Workflow state was modified concurrently. Please refresh and retry." });
        }

        await eventBus.PublishAsync(new WorkflowCompletedIntegrationEvent
        {
            WorkflowInstanceId = instance.Id,
            Title = instance.WorkflowTemplate.Name,
            Status = "Rejected",
            TenantId = tenantId,
            EntityType = instance.EntityType,
            EntityId = instance.EntityId
        });

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "WorkflowInstance",
            entityId: instance.Id.ToString(),
            action: "Reject",
            oldValues: $"StepOrder: {currentStep.StepOrder}, Status: Pending",
            newValues: "Status: Rejected");

        return Results.Ok(ToInstanceDto(instance));
    }

    private static async Task<(IResult? Error, WorkflowInstance? Instance, WorkflowStep? CurrentStep, Guid UserId, Guid TenantId)> TryLoadAuthorizedPendingStepAsync(
        Guid id,
        StepActionRequest? request,
        HttpContext httpContext,
        WorkflowDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return (authError, null, null, userId, tenantId);
        }

        if (request is null)
        {
            return (Results.BadRequest(new { Message = "Request body is required." }), null, null, userId, tenantId);
        }

        var instance = await dbContext.Instances
            .Include(i => i.WorkflowTemplate)
                .ThenInclude(t => t.Steps)
            .Include(i => i.HistoryEntries)
            .FirstOrDefaultAsync(i => i.Id == id && i.TenantId == tenantId);

        if (instance == null)
        {
            return (Results.NotFound(), null, null, userId, tenantId);
        }

        if (instance.Status != "Pending")
        {
            return (Results.Conflict(new { Message = "Workflow is already completed." }), null, null, userId, tenantId);
        }

        var currentStep = instance.WorkflowTemplate.Steps
            .FirstOrDefault(s => s.StepOrder == instance.CurrentStepOrder);

        if (currentStep == null)
        {
            return (Results.BadRequest(new { Message = "Invalid step state." }), null, null, userId, tenantId);
        }

        if (!httpContext.User.HasAnyRole(
            currentStep.AssignedRole,
            PlatformRoles.SystemAdmin,
            PlatformRoles.OrganizationAdmin,
            PlatformRoles.Admin))
        {
            return (Results.Forbid(), null, null, userId, tenantId);
        }

        return (null, instance, currentStep, userId, tenantId);
    }

    private static IResult? TryGetUserContextOrError(HttpContext httpContext, out Guid userId, out Guid tenantId)
    {
        if (httpContext.TryGetUserContext(out userId, out tenantId))
        {
            return null;
        }

        return userId == Guid.Empty ? Results.Unauthorized() : Results.Forbid();
    }

    private static WorkflowTemplateDto ToTemplateDto(WorkflowTemplate template)
    {
        return new WorkflowTemplateDto(
            template.Id,
            template.TenantId,
            template.Name,
            template.Description,
            template.IsActive,
            template.Version,
            template.Steps
                .OrderBy(s => s.StepOrder)
                .Select(s => new WorkflowStepDto(
                    s.StepId,
                    s.WorkflowTemplateId,
                    s.StepOrder,
                    s.StepName,
                    s.AssignedRole,
                    s.DueInDays,
                    s.IsRequired))
                .ToList());
    }

    private static WorkflowInstanceDto ToInstanceDto(WorkflowInstance instance, WorkflowTemplate? templateOverride = null)
    {
        var template = templateOverride ?? instance.WorkflowTemplate;
        return new WorkflowInstanceDto(
            instance.Id,
            instance.TenantId,
            instance.WorkflowTemplateId,
            template is null ? null : ToTemplateDto(template),
            instance.EntityType,
            instance.EntityId,
            instance.CurrentStepOrder,
            instance.Status,
            instance.ConcurrencyStamp,
            instance.HistoryEntries
                .OrderBy(h => h.ActionDate)
                .Select(h => new WorkflowHistoryDto(
                    h.HistoryId,
                    h.WorkflowInstanceId,
                    h.StepId,
                    h.Action,
                    h.UserId,
                    h.Comments,
                    h.ActionDate))
                .ToList());
    }

    private static Task PublishAuditLogAsync(
        IEventBus eventBus,
        HttpContext httpContext,
        Guid tenantId,
        Guid userId,
        string entityType,
        string entityId,
        string action,
        string oldValues,
        string newValues)
    {
        var userAgent = httpContext.Request.Headers.UserAgent.ToString();
        return eventBus.PublishAsync(new AuditLogCreatedIntegrationEvent
        {
            TenantId = tenantId,
            UserId = userId,
            ServiceName = "WorkflowService",
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            OldValues = oldValues,
            NewValues = newValues,
            IPAddress = httpContext.GetClientIpAddress(),
            UserAgent = string.IsNullOrWhiteSpace(userAgent) ? "Unknown" : userAgent,
            CorrelationId = httpContext.TraceIdentifier,
            TraceId = httpContext.TraceIdentifier,
            Outcome = "Success"
        });
    }
}
