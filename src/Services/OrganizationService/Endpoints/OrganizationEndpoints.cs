using Contracts;
using EventBus.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrganizationService.Domain;
using OrganizationService.Infrastructure;

namespace OrganizationService.Endpoints;

public static class OrganizationEndpoints
{
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/organizations").RequireAuthorization();

        group.MapPost("/", CreateOrganizationAsync);
        group.MapGet("/{id:guid}", GetOrganizationAsync);

        return endpoints;
    }

    public record CreateOrganizationRequest(string Name, string TenantId, string Domain);

    private static async Task<IResult> CreateOrganizationAsync(
        CreateOrganizationRequest request,
        HttpContext httpContext,
        OrganizationDbContext dbContext,
        IEventBus eventBus)
    {
        if (!httpContext.User.HasAnyRole(PlatformRoles.SystemAdmin))
        {
            return Results.Forbid();
        }

        if (string.IsNullOrWhiteSpace(request.Name)
            || string.IsNullOrWhiteSpace(request.TenantId)
            || string.IsNullOrWhiteSpace(request.Domain))
        {
            return Results.BadRequest(new { Message = "Name, TenantId, and Domain are required." });
        }

        var name = request.Name.Trim();
        var tenantKey = request.TenantId.Trim();
        var domain = request.Domain.Trim();

        var exists = await dbContext.Organizations.AnyAsync(x => x.TenantId == tenantKey);
        if (exists)
        {
            return Results.Conflict(new { Message = $"Tenant ID {tenantKey} is already in use." });
        }

        var organization = new Organization(
            Guid.NewGuid(),
            name,
            tenantKey,
            domain
        );

        dbContext.Organizations.Add(organization);
        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { Message = $"Tenant ID {tenantKey} is already in use." });
        }

        await eventBus.PublishAsync(new OrganizationCreatedIntegrationEvent
        {
            OrganizationId = organization.Id,
            Name = organization.Name,
            TenantId = organization.Id,
            TenantKey = organization.TenantId
        });

        return Results.Created($"/api/v1/organizations/{organization.Id}", organization);
    }

    private static async Task<IResult> GetOrganizationAsync(
        Guid id,
        HttpContext httpContext,
        OrganizationDbContext dbContext)
    {
        if (!httpContext.User.HasAnyRole(PlatformRoles.SystemAdmin)
            && (!httpContext.TryGetTenantId(out var callerTenantId) || callerTenantId != id))
        {
            return Results.Forbid();
        }

        var organization = await dbContext.Organizations.FindAsync(id);
        if (organization == null)
        {
            return Results.NotFound();
        }

        return Results.Ok(organization);
    }
}
