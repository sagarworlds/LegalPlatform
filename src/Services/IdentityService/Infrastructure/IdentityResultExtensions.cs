using Microsoft.AspNetCore.Identity;

namespace IdentityService.Infrastructure;

internal static class IdentityResultExtensions
{
    /// <summary>True when the write was refused only because the account had changed since it was read.</summary>
    public static bool IsConcurrencyFailure(this IdentityResult result) =>
        result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure));
}
