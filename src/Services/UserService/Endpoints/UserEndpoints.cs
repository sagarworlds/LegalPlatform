using Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using UserService.Domain;
using UserService.Infrastructure;

namespace UserService.Endpoints;

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/users").RequireAuthorization();

        group.MapGet("/{id:guid}", GetProfileAsync);
        group.MapPut("/{id:guid}", UpdateProfileAsync);

        return endpoints;
    }

    private static async Task<IResult> GetProfileAsync(Guid id, HttpContext httpContext, UserDbContext dbContext)
    {
        if (!httpContext.TryGetUserId(out var callerUserId))
        {
            return Results.Unauthorized();
        }

        var profile = await dbContext.UserProfiles.FindAsync(id);
        if (profile == null)
        {
            return Results.NotFound();
        }

        if (!CanAccessProfile(httpContext, callerUserId, id, profile))
        {
            return Results.Forbid();
        }

        return Results.Ok(profile);
    }

    public record UpdateProfileRequest(string FirstName, string LastName, string? PhoneNumber, string? AvatarUrl);

    private static async Task<IResult> UpdateProfileAsync(
        Guid id,
        UpdateProfileRequest request,
        HttpContext httpContext,
        UserDbContext dbContext)
    {
        if (!httpContext.TryGetUserId(out var callerUserId))
        {
            return Results.Unauthorized();
        }

        var profile = await dbContext.UserProfiles.FindAsync(id);
        if (profile == null)
        {
            return Results.NotFound();
        }

        if (!CanAccessProfile(httpContext, callerUserId, id, profile))
        {
            return Results.Forbid();
        }

        if (string.IsNullOrWhiteSpace(request.FirstName) || string.IsNullOrWhiteSpace(request.LastName))
        {
            return Results.BadRequest(new { Message = "FirstName and LastName are required." });
        }

        string? validatedAvatarUrl = null;
        if (!string.IsNullOrWhiteSpace(request.AvatarUrl))
        {
            var trimmedAvatarUrl = request.AvatarUrl.Trim();
            if (!Uri.TryCreate(trimmedAvatarUrl, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return Results.BadRequest(new { Message = "AvatarUrl must be a valid HTTP or HTTPS URL." });
            }

            validatedAvatarUrl = trimmedAvatarUrl;
        }

        profile.FirstName = request.FirstName.Trim();
        profile.LastName = request.LastName.Trim();
        profile.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        profile.AvatarUrl = validatedAvatarUrl;

        await dbContext.SaveChangesAsync();

        return Results.Ok(profile);
    }

    private static bool CanAccessProfile(HttpContext httpContext, Guid callerUserId, Guid targetProfileId, UserProfile profile)
    {
        if (callerUserId == targetProfileId || httpContext.User.HasAnyRole(PlatformRoles.SystemAdmin))
        {
            return true;
        }

        return httpContext.User.HasAnyRole(PlatformRoles.OrganizationAdmin, PlatformRoles.Admin)
            && httpContext.TryGetTenantId(out var callerTenantId)
            && profile.OrganizationId == callerTenantId;
    }
}
