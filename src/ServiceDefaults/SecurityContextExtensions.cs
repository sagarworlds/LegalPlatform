using System.Security.Claims;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Shared JWT claim extraction helpers enforcing non-empty user and tenant identity across services.
/// </summary>
public static class SecurityContextExtensions
{
    public static bool TryGetUserId(this HttpContext httpContext, out Guid userId)
    {
        var userIdStr = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.User.FindFirstValue("nameid")
            ?? httpContext.User.FindFirstValue("sub");

        if (Guid.TryParse(userIdStr, out userId) && userId != Guid.Empty)
        {
            return true;
        }

        userId = Guid.Empty;
        return false;
    }

    public static bool TryGetTenantId(this HttpContext httpContext, out Guid tenantId)
    {
        var tenantIdStr = httpContext.User.FindFirstValue("organizationId")
            ?? httpContext.User.FindFirstValue("tenant_id");

        if (Guid.TryParse(tenantIdStr, out tenantId) && tenantId != Guid.Empty)
        {
            return true;
        }

        tenantId = Guid.Empty;
        return false;
    }

    public static bool TryGetUserContext(this HttpContext httpContext, out Guid userId, out Guid tenantId)
    {
        var hasUser = httpContext.TryGetUserId(out userId);
        var hasTenant = httpContext.TryGetTenantId(out tenantId);
        return hasUser && hasTenant;
    }

    public static IReadOnlyCollection<string> GetAllRoles(this ClaimsPrincipal principal)
    {
        return principal.Claims
            .Where(c => c.Type == ClaimTypes.Role || string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static bool HasAnyRole(this ClaimsPrincipal principal, params string[] allowedRoles)
    {
        if (allowedRoles.Length == 0)
        {
            return false;
        }

        var callerRoles = principal.GetAllRoles();
        return callerRoles.Any(role => allowedRoles.Contains(role, StringComparer.OrdinalIgnoreCase));
    }

    public static string GetClientIpAddress(this HttpContext httpContext)
    {
        return httpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
    }
}
