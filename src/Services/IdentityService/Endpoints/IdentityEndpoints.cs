using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using IdentityService.Domain;
using IdentityService.Infrastructure;
using IdentityService.Models;
using Auditing;
using EventBus.Abstractions;
using Contracts;
using ServiceDefaults.Security;

namespace IdentityService.Endpoints;

public static class IdentityEndpoints
{
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/identity");

        group.MapPost("/register", RegisterAsync);
        group.MapPost("/login", LoginAsync);
        group.MapPost("/refresh", RefreshTokenAsync);

        return endpoints;
    }

    /// <summary>
    /// Registration is open to anyone, but placing the new account in an organization is not: a client-supplied
    /// <c>OrganizationId</c> used to be trusted, so anyone could join any tenant by knowing its id. Now only a
    /// SystemAdmin, or an OrganizationAdmin of that same organization, may register someone into it. Everyone else
    /// gets an organization-less account, which the tenant-scoped services refuse until an administrator assigns one.
    /// </summary>
    internal static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IdentityDbContext dbContext,
        IEventBus eventBus,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        if (request.OrganizationId.HasValue && !CanPlaceUserInOrganization(httpContext.User, request.OrganizationId.Value))
        {
            await audit.PublishAsync(httpContext, new AuditEntry(Guid.Empty, Guid.Empty, "User",
                EntityId: "RegistrationDenied", Action: "Register",
                NewValues: $"Email: {request.Email}, Reason: caller may not place users in organization {request.OrganizationId}",
                Success: false));
            await dbContext.SaveChangesAsync();

            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Organization membership requires an administrator",
                detail: "Register without an organizationId, or sign in as an administrator of that organization.");
        }

        var userExists = await userManager.FindByEmailAsync(request.Email);
        if (userExists != null)
        {
            await audit.PublishAsync(httpContext, new AuditEntry(request.OrganizationId ?? Guid.Empty, Guid.Empty, "User",
                EntityId: "RegistrationFailed", Action: "Register",
                NewValues: $"Email: {request.Email}, Reason: User already exists",
                Success: false));
            await dbContext.SaveChangesAsync();

            return Results.BadRequest(new { Message = "User already exists with this email." });
        }

        var user = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            // The request marks names optional but the columns are NOT NULL; a null reached the database and failed the insert.
            FirstName = request.FirstName ?? string.Empty,
            LastName = request.LastName ?? string.Empty,
            OrganizationId = request.OrganizationId,
            SecurityStamp = Guid.NewGuid().ToString()
        };

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return Results.BadRequest(result.Errors);
        }

        var roleResult = await userManager.AddToRoleAsync(user, Roles.User);
        if (!roleResult.Succeeded)
        {
            // An account without even the base role would be unusable, and a retry would report "already exists".
            var logger = loggerFactory.CreateLogger(typeof(IdentityEndpoints).FullName!);
            logger.LogError("Could not assign role {Role} to new user {UserId}: {Errors}. Removing the account.",
                Roles.User, user.Id, string.Join("; ", roleResult.Errors.Select(e => e.Description)));
            await userManager.DeleteAsync(user);

            return Results.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Registration failed",
                detail: "The account could not be completed. Please try again later.");
        }

        // UserManager committed the account itself above, so these events can only be staged after it: the rows written here
        // are atomic with each other, but a crash between the two commits would lose them. Every other service stages its
        // events in the same SaveChanges as the data they describe.
        await eventBus.PublishAsync(new UserRegisteredIntegrationEvent
        {
            UserId = user.Id,
            Email = request.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            OrganizationId = user.OrganizationId
        });

        await audit.PublishAsync(httpContext, new AuditEntry(user.OrganizationId ?? Guid.Empty, user.Id, "User",
            EntityId: user.Id.ToString(), Action: "Register",
            NewValues: $"Email: {user.Email}"));
        await dbContext.SaveChangesAsync();

        return Results.Ok(new { Message = "User registered successfully." });
    }

    private static bool CanPlaceUserInOrganization(ClaimsPrincipal caller, Guid organizationId)
    {
        if (!caller.TryGetUserContext(out var context))
        {
            return false;
        }

        return context.IsInRole(Roles.SystemAdmin)
            || (context.IsInRole(Roles.OrganizationAdmin) && context.TenantId == organizationId);
    }

    internal static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        IPasswordSignIn passwordSignIn,
        UserManager<ApplicationUser> userManager,
        IdentityDbContext dbContext,
        ITokenService tokenService,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        var (user, refusal) = await passwordSignIn.SignInAsync(request.Email, request.Password);
        if (user is null)
        {
            await audit.PublishAsync(httpContext, new AuditEntry(Guid.Empty, Guid.Empty, "User",
                EntityId: "LoginFailed", Action: "Login",
                NewValues: $"Email: {request.Email}, Reason: {refusal}",
                Success: false));
            await dbContext.SaveChangesAsync();

            // One answer for an unknown account, a wrong password and a locked account, so a caller cannot tell which it was.
            return Results.Unauthorized();
        }

        var roles = await userManager.GetRolesAsync(user);
        var accessToken = tokenService.GenerateAccessToken(user, roles);
        var refreshToken = tokenService.GenerateRefreshToken();

        var stored = await StoreNewSessionAsync(userManager, dbContext, user, refreshToken);
        if (!stored.Succeeded)
        {
            // Handing out a refresh token that was not stored would look like a sign-in and then fail at the first refresh.
            LogNotStored(loggerFactory, user.Id, stored);
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Sign-in collided with another change",
                detail: "Please sign in again.");
        }

        await audit.PublishAsync(httpContext, new AuditEntry(user.OrganizationId ?? Guid.Empty, user.Id, "User",
            EntityId: user.Id.ToString(), Action: "Login",
            NewValues: $"Email: {user.Email}"));
        await dbContext.SaveChangesAsync();

        return Results.Ok(new AuthResponse(accessToken, refreshToken, DateTime.UtcNow.AddMinutes(60)));
    }

    internal static async Task<IResult> RefreshTokenAsync(
        RefreshTokenRequest request,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IdentityDbContext dbContext,
        ITokenService tokenService,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        // Both are needed. A missing refresh token must never "match" an account that has none stored.
        if (string.IsNullOrWhiteSpace(request.AccessToken) || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return InvalidSession();
        }

        string? userId;
        try
        {
            userId = tokenService.GetPrincipalFromExpiredToken(request.AccessToken).FindFirstValue(ClaimTypes.NameIdentifier);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            // The reason stays in the log: the library's messages describe how tokens are checked.
            loggerFactory.CreateLogger(typeof(IdentityEndpoints).FullName!)
                .LogWarning(ex, "Refused a session refresh: the access token is not one this service issued.");
            return InvalidSession();
        }

        var user = string.IsNullOrEmpty(userId) ? null : await userManager.FindByIdAsync(userId);
        if (user is null || !HoldsRefreshToken(user, request.RefreshToken))
        {
            return InvalidSession();
        }

        var roles = await userManager.GetRolesAsync(user);
        var newAccessToken = tokenService.GenerateAccessToken(user, roles);
        var newRefreshToken = tokenService.GenerateRefreshToken();

        // The expiry set at sign-in is kept, so a session still ends a week after the password was last typed.
        user.RefreshToken = newRefreshToken;
        var stored = await userManager.UpdateAsync(user);
        if (!stored.Succeeded)
        {
            // Most likely another refresh with the same token got there first. A refresh token works once.
            LogNotStored(loggerFactory, user.Id, stored);
            return InvalidSession();
        }

        await audit.PublishAsync(httpContext, new AuditEntry(user.OrganizationId ?? Guid.Empty, user.Id, "User",
            EntityId: user.Id.ToString(), Action: "RefreshToken",
            NewValues: $"Email: {user.Email}"));
        await dbContext.SaveChangesAsync();

        return Results.Ok(new AuthResponse(newAccessToken, newRefreshToken, DateTime.UtcNow.AddMinutes(60)));
    }

    /// <summary>Stores a new session on the account, over whatever another request wrote in the meantime.</summary>
    /// <remarks>
    /// For sign-in only, where the password has just been checked, so two sign-ins at the same moment both succeed.
    /// A refresh must not retry like this: the token it presented may be the one the other request just used up.
    /// </remarks>
    private static async Task<IdentityResult> StoreNewSessionAsync(
        UserManager<ApplicationUser> userManager,
        IdentityDbContext dbContext,
        ApplicationUser user,
        string refreshToken)
    {
        // Bounded so that an account which keeps changing cannot hold the request for ever.
        const int maxWrites = 10;

        for (var write = 1; ; write++)
        {
            user.RefreshToken = refreshToken;
            user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(7);
            var result = await userManager.UpdateAsync(user);
            if (result.Succeeded || write == maxWrites || !result.IsConcurrencyFailure())
            {
                return result;
            }

            await dbContext.Entry(user).ReloadAsync();
        }
    }

    private static IResult InvalidSession() => Results.BadRequest(new { Message = "Invalid refresh token or session expired." });

    private static bool HoldsRefreshToken(ApplicationUser user, string presented) =>
        !string.IsNullOrEmpty(user.RefreshToken)
        // False when there is no expiry at all.
        && user.RefreshTokenExpiryTime > DateTime.UtcNow
        // Takes the same time wherever the first difference is, so the stored token cannot be found piece by piece.
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(user.RefreshToken), Encoding.UTF8.GetBytes(presented));

    private static void LogNotStored(ILoggerFactory loggerFactory, Guid userId, IdentityResult result) =>
        loggerFactory.CreateLogger(typeof(IdentityEndpoints).FullName!).LogWarning(
            "Could not store the session of user {UserId}: {Errors}", userId, string.Join("; ", result.Errors.Select(e => e.Description)));
}
