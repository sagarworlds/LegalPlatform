using IdentityService.Domain;

namespace IdentityService.Infrastructure;

/// <summary>Checks an email and password, with account lockout.</summary>
public interface IPasswordSignIn
{
    /// <summary>Tries to sign in. A refused attempt is a result, not an exception.</summary>
    /// <param name="email">The email the caller typed.</param>
    /// <param name="password">The password the caller typed.</param>
    /// <returns>The account on success; otherwise the reason, which belongs in the audit log and not in the response.</returns>
    /// <exception cref="InvalidOperationException">The account's sign-in state could not be written.</exception>
    Task<SignInAttempt> SignInAsync(string? email, string? password);
}

/// <summary>Outcome of <see cref="IPasswordSignIn.SignInAsync"/>: exactly one of the two values is set.</summary>
/// <param name="User">The signed-in account.</param>
/// <param name="Refusal">Why the attempt was refused.</param>
public sealed record SignInAttempt(ApplicationUser? User, string? Refusal);
