using IdentityService.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace IdentityService.Infrastructure;

/// <summary>
/// Password sign-in with lockout: after <see cref="LockoutOptions.MaxFailedAccessAttempts"/> failures in a row the account is
/// refused for <see cref="LockoutOptions.DefaultLockoutTimeSpan"/>, whatever password is then given.
/// </summary>
/// <remarks>
/// Every attempt is counted as a failure <em>before</em> the password is checked, and the count is cleared when the password
/// turns out to be right. The usual order (check, then count) lets any number of guesses sent at the same moment all be
/// checked, because each sees the count from before the others. Counting first makes every attempt claim one of the allowed
/// places, and the account's concurrency stamp stops two attempts from claiming the same one.
/// </remarks>
public sealed class PasswordSignIn : IPasswordSignIn
{
    // A write is retried only because another one got in first, and a locked account ends the retrying. This bounds the rest.
    private const int MaxWriteAttempts = 10;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IdentityDbContext _dbContext;
    private readonly ILogger<PasswordSignIn> _logger;

    public PasswordSignIn(UserManager<ApplicationUser> userManager, IdentityDbContext dbContext, ILogger<PasswordSignIn> logger)
    {
        _userManager = userManager;
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<SignInAttempt> SignInAsync(string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return Refused("Email or password missing");
        }

        var user = await _userManager.FindByEmailAsync(email);
        if (user is null)
        {
            return Refused("Unknown account");
        }

        // Identity can exempt an account from lockout; such an account is not counted at all.
        var counted = await _userManager.GetLockoutEnabledAsync(user);
        if (counted && !await TryCountAttemptAsync(user))
        {
            return Refused("Account locked");
        }

        if (!await _userManager.CheckPasswordAsync(user, password))
        {
            if (counted && await _userManager.IsLockedOutAsync(user))
            {
                _logger.LogWarning("User {UserId} is locked out until {LockoutEnd} after repeated failed sign-ins.", user.Id, user.LockoutEnd);
            }

            return Refused("Wrong password");
        }

        if (counted)
        {
            await ClearFailuresAsync(user);
        }

        return new SignInAttempt(user, Refusal: null);
    }

    private static SignInAttempt Refused(string reason) => new(User: null, reason);

    /// <returns>False when the password must not be checked: the account is locked, or the attempt could not be counted.</returns>
    private async Task<bool> TryCountAttemptAsync(ApplicationUser user)
    {
        for (var write = 1; write <= MaxWriteAttempts; write++)
        {
            if (await _userManager.IsLockedOutAsync(user))
            {
                return false;
            }

            // On reaching the limit this also sets the lockout end; this attempt is still the last one allowed to be checked.
            var result = await _userManager.AccessFailedAsync(user);
            if (result.Succeeded)
            {
                return true;
            }

            await ReloadAfterConflictAsync(user, result);
        }

        _logger.LogWarning("Refused a sign-in for user {UserId}: the account kept changing while the attempt was being counted.", user.Id);
        return false;
    }

    private async Task ClearFailuresAsync(ApplicationUser user)
    {
        for (var write = 1; write <= MaxWriteAttempts; write++)
        {
            // Resetting the count writes nothing when it is already zero, which it is if this attempt was the last one
            // allowed, so the lockout end that attempt set has to be cleared separately.
            var result = user.LockoutEnd is null
                ? IdentityResult.Success
                : await _userManager.SetLockoutEndDateAsync(user, null);
            if (result.Succeeded)
            {
                result = await _userManager.ResetAccessFailedCountAsync(user);
            }

            if (result.Succeeded)
            {
                return;
            }

            await ReloadAfterConflictAsync(user, result);
        }

        _logger.LogWarning("Could not clear the failed sign-in count of user {UserId}: the account kept changing.", user.Id);
    }

    // Identity reports a lost concurrency race as a failed result. Any other failure is a fault to surface, not to retry.
    private async Task ReloadAfterConflictAsync(ApplicationUser user, IdentityResult result)
    {
        if (!result.IsConcurrencyFailure())
        {
            throw new InvalidOperationException(
                $"Could not update the sign-in state of user {user.Id}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }

        await _dbContext.Entry(user).ReloadAsync();
    }
}
