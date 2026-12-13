using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Contracts;
using EventBus.Abstractions;
using IdentityService.Domain;
using IdentityService.Infrastructure;
using IdentityService.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace IdentityService.Endpoints;

public static class IdentityEndpoints
{
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/identity");

        group.MapPost("/register", RegisterAsync);
        group.MapPost("/users", CreateUserAsync).RequireAuthorization();
        group.MapPost("/login", LoginAsync);
        group.MapPost("/refresh", RefreshTokenAsync);

        return endpoints;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IEventBus eventBus)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.FirstName)
            || string.IsNullOrWhiteSpace(request.LastName))
        {
            return Results.BadRequest(new { Message = "Email, password, first name, and last name are required." });
        }

        if (request.OrganizationId.HasValue)
        {
            if (httpContext.User.Identity?.IsAuthenticated != true)
            {
                return Results.BadRequest(new { Message = "Unauthenticated callers cannot specify OrganizationId." });
            }

            if (!CanManageOrganization(httpContext, request.OrganizationId.Value))
            {
                return Results.Forbid();
            }

            if (request.OrganizationId.Value == Guid.Empty)
            {
                return Results.BadRequest(new { Message = "OrganizationId cannot be empty." });
            }
        }

        var email = request.Email.Trim();
        var userExists = await userManager.FindByEmailAsync(email);
        if (userExists != null)
        {
            await PublishAuditLogAsync(
                eventBus,
                httpContext,
                tenantId: Guid.Empty,
                userId: Guid.Empty,
                entityId: "RegistrationFailed",
                action: "Register",
                newValues: $"Email: {email}, Reason: User already exists",
                outcome: "Failure");
            return Results.BadRequest(new { Message = "User already exists with this email." });
        }

        return await ProvisionUserAsync(
            email,
            request.Password,
            request.FirstName.Trim(),
            request.LastName.Trim(),
            request.OrganizationId,
            PlatformRoles.User,
            actorUserId: null,
            action: "Register",
            isCreateEndpoint: false,
            httpContext,
            userManager,
            eventBus);
    }

    private static async Task<IResult> CreateUserAsync(
        CreateUserRequest request,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IEventBus eventBus)
    {
        var isSystemAdmin = httpContext.User.HasAnyRole(PlatformRoles.SystemAdmin);
        var isOrgAdmin = httpContext.User.HasAnyRole(PlatformRoles.OrganizationAdmin);
        if (!isSystemAdmin && !isOrgAdmin)
        {
            return Results.Forbid();
        }

        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Password)
            || string.IsNullOrWhiteSpace(request.FirstName)
            || string.IsNullOrWhiteSpace(request.LastName)
            || !request.OrganizationId.HasValue
            || request.OrganizationId.Value == Guid.Empty)
        {
            return Results.BadRequest(new { Message = "Email, password, first name, last name, and a valid OrganizationId are required." });
        }

        var canonicalRole = string.IsNullOrWhiteSpace(request.Role)
            ? null
            : PlatformRoles.All.FirstOrDefault(r => string.Equals(r, request.Role.Trim(), StringComparison.OrdinalIgnoreCase));
        if (canonicalRole == null)
        {
            return Results.BadRequest(new { Message = "A valid platform role is required." });
        }

        if (!isSystemAdmin)
        {
            if (string.Equals(canonicalRole, PlatformRoles.SystemAdmin, StringComparison.Ordinal)
                || !httpContext.TryGetTenantId(out var callerTenantId)
                || callerTenantId != request.OrganizationId.Value)
            {
                return Results.Forbid();
            }
        }

        var email = request.Email.Trim();
        var actorUserId = httpContext.TryGetUserId(out var callerUserId) ? callerUserId : Guid.Empty;
        var userExists = await userManager.FindByEmailAsync(email);
        if (userExists != null)
        {
            await PublishAuditLogAsync(
                eventBus,
                httpContext,
                tenantId: request.OrganizationId.Value,
                userId: actorUserId,
                entityId: "ProvisioningFailed",
                action: "CreateUser",
                newValues: $"Email: {email}, Reason: User already exists",
                outcome: "Failure");
            return Results.Conflict(new { Message = "User already exists with this email." });
        }

        return await ProvisionUserAsync(
            email,
            request.Password,
            request.FirstName.Trim(),
            request.LastName.Trim(),
            request.OrganizationId.Value,
            canonicalRole,
            actorUserId: actorUserId,
            action: "CreateUser",
            isCreateEndpoint: true,
            httpContext,
            userManager,
            eventBus);
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ITokenService tokenService,
        IConfiguration configuration,
        IEventBus eventBus)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.BadRequest(new { Message = "Email and password are required." });
        }

        var email = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(email);

        if (user != null && await userManager.IsLockedOutAsync(user))
        {
            await PublishAuditLogAsync(
                eventBus,
                httpContext,
                tenantId: Guid.Empty,
                userId: Guid.Empty,
                entityId: "LoginFailed",
                action: "Login",
                newValues: $"Email: {email}, Reason: Account locked out",
                outcome: "Failure");
            return Results.StatusCode(StatusCodes.Status423Locked);
        }

        if (user == null || !await userManager.CheckPasswordAsync(user, request.Password))
        {
            if (user != null)
            {
                await userManager.AccessFailedAsync(user);
            }

            await PublishAuditLogAsync(
                eventBus,
                httpContext,
                tenantId: Guid.Empty,
                userId: Guid.Empty,
                entityId: "LoginFailed",
                action: "Login",
                newValues: $"Email: {email}",
                outcome: "Failure");
            return Results.Unauthorized();
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var roles = await userManager.GetRolesAsync(user);
        var accessToken = tokenService.GenerateAccessToken(user, roles);
        var refreshToken = tokenService.GenerateRefreshToken();

        user.RefreshToken = refreshToken;
        user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(7);
        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            return Results.Conflict(new { Message = "Unable to update user session due to a concurrent update." });
        }

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId: user.OrganizationId ?? Guid.Empty,
            userId: user.Id,
            entityId: user.Id.ToString(),
            action: "Login",
            newValues: $"Email: {user.Email}",
            outcome: "Success");

        var expiryMinutes = TokenService.GetExpiryMinutes(configuration);
        return Results.Ok(new AuthResponse(accessToken, refreshToken, DateTime.UtcNow.AddMinutes(expiryMinutes)));
    }

    private static async Task<IResult> RefreshTokenAsync(
        RefreshTokenRequest request,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        ITokenService tokenService,
        IConfiguration configuration,
        IEventBus eventBus)
    {
        if (string.IsNullOrWhiteSpace(request.AccessToken) || string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Results.BadRequest(new { Message = "AccessToken and RefreshToken are required." });
        }

        try
        {
            var principal = tokenService.GetPrincipalFromExpiredToken(request.AccessToken);
            if (!TryGetUserIdFromPrincipal(principal, out var userId))
            {
                return Results.Unauthorized();
            }

            var user = await userManager.FindByIdAsync(userId.ToString());
            if (user == null
                || string.IsNullOrWhiteSpace(user.RefreshToken)
                || !user.RefreshTokenExpiryTime.HasValue
                || user.RefreshTokenExpiryTime.Value <= DateTime.UtcNow)
            {
                return Results.Unauthorized();
            }

            var expectedBytes = Encoding.UTF8.GetBytes(user.RefreshToken);
            var providedBytes = Encoding.UTF8.GetBytes(request.RefreshToken);
            if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
            {
                return Results.Unauthorized();
            }

            var roles = await userManager.GetRolesAsync(user);
            var newAccessToken = tokenService.GenerateAccessToken(user, roles);
            var newRefreshToken = tokenService.GenerateRefreshToken();

            user.RefreshToken = newRefreshToken;
            user.RefreshTokenExpiryTime = DateTime.UtcNow.AddDays(7);
            var updateResult = await userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                return Results.Conflict(new { Message = "Unable to rotate refresh token due to a concurrent update." });
            }

            await PublishAuditLogAsync(
                eventBus,
                httpContext,
                tenantId: user.OrganizationId ?? Guid.Empty,
                userId: user.Id,
                entityId: user.Id.ToString(),
                action: "RefreshToken",
                newValues: $"Email: {user.Email}",
                outcome: "Success");

            var expiryMinutes = TokenService.GetExpiryMinutes(configuration);
            return Results.Ok(new AuthResponse(newAccessToken, newRefreshToken, DateTime.UtcNow.AddMinutes(expiryMinutes)));
        }
        catch (SecurityTokenException)
        {
            return Results.Unauthorized();
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { Message = ex.Message });
        }
    }

    private static async Task<IResult> ProvisionUserAsync(
        string email,
        string password,
        string firstName,
        string lastName,
        Guid? organizationId,
        string role,
        Guid? actorUserId,
        string action,
        bool isCreateEndpoint,
        HttpContext httpContext,
        UserManager<ApplicationUser> userManager,
        IEventBus eventBus)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            OrganizationId = organizationId,
            SecurityStamp = Guid.NewGuid().ToString()
        };

        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            return Results.BadRequest(result.Errors);
        }

        var roleResult = await userManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
        {
            await userManager.DeleteAsync(user);
            return Results.Problem("Failed to assign user role.", statusCode: StatusCodes.Status500InternalServerError);
        }

        await eventBus.PublishAsync(new UserRegisteredIntegrationEvent
        {
            UserId = user.Id,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            OrganizationId = user.OrganizationId
        });

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId: user.OrganizationId ?? Guid.Empty,
            userId: actorUserId ?? user.Id,
            entityId: user.Id.ToString(),
            action: action,
            newValues: $"Email: {user.Email}, Role: {role}",
            outcome: "Success");

        if (isCreateEndpoint)
        {
            return Results.Created($"/api/v1/users/{user.Id}", new
            {
                UserId = user.Id,
                user.Email,
                user.FirstName,
                user.LastName,
                user.OrganizationId,
                Role = role
            });
        }

        return Results.Ok(new { Message = "User registered successfully." });
    }

    private static bool CanManageOrganization(HttpContext httpContext, Guid targetOrganizationId)
    {
        if (httpContext.User.HasAnyRole(PlatformRoles.SystemAdmin))
        {
            return true;
        }

        return httpContext.User.HasAnyRole(PlatformRoles.OrganizationAdmin)
            && targetOrganizationId != Guid.Empty
            && httpContext.TryGetTenantId(out var callerTenantId)
            && callerTenantId == targetOrganizationId;
    }

    private static bool TryGetUserIdFromPrincipal(ClaimsPrincipal principal, out Guid userId)
    {
        var userIdStr = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("nameid")
            ?? principal.FindFirstValue("sub");

        if (Guid.TryParse(userIdStr, out userId) && userId != Guid.Empty)
        {
            return true;
        }

        userId = Guid.Empty;
        return false;
    }

    private static Task PublishAuditLogAsync(
        IEventBus eventBus,
        HttpContext httpContext,
        Guid tenantId,
        Guid userId,
        string entityId,
        string action,
        string newValues,
        string outcome)
    {
        return eventBus.PublishAsync(new AuditLogCreatedIntegrationEvent
        {
            TenantId = tenantId,
            UserId = userId,
            ServiceName = "IdentityService",
            EntityType = "User",
            EntityId = entityId,
            Action = action,
            OldValues = string.Empty,
            NewValues = newValues,
            IPAddress = httpContext.GetClientIpAddress(),
            UserAgent = httpContext.Request.Headers["User-Agent"].ToString() ?? "Unknown",
            CorrelationId = httpContext.TraceIdentifier,
            TraceId = httpContext.TraceIdentifier,
            Outcome = outcome
        });
    }
}
