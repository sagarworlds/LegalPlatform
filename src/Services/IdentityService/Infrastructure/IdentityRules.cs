using Microsoft.AspNetCore.Identity;

namespace IdentityService.Infrastructure;

/// <summary>The password and lockout rules, in one place so the tests run with exactly what the service runs with.</summary>
internal static class IdentityRules
{
    /// <summary>Applies the rules to ASP.NET Core Identity's options.</summary>
    /// <param name="options">The options being configured.</param>
    public static void Apply(IdentityOptions options)
    {
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequiredLength = 6;

        // Five failures in a row pause password sign-in for the account for a quarter of an hour.
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    }
}
