using Auditing;
using Contracts;
using FluentAssertions;
using IdentityService.Domain;
using IdentityService.Endpoints;
using IdentityService.Infrastructure;
using IdentityService.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>Sign-in lockout and session refresh, through the real endpoints and ASP.NET Core Identity.</summary>
public sealed class IdentitySignInTests : IDisposable
{
    private const string Email = "counsel@firm.com";
    private const string Password = "correct-horse";

    private readonly FakeEventBus _bus = new();
    private readonly IdentityHarness _identity;
    private readonly IAuditPublisher _audit;
    private readonly ITokenService _tokens;

    public IdentitySignInTests()
    {
        _identity = new IdentityHarness(bus: _bus);
        _audit = TestAudit.For(_bus, "IdentityService");
        _tokens = new TokenService(JwtSettings.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Secret"] = "a-test-signing-key-that-is-long-enough-for-hmac-sha256",
                ["JwtSettings:Issuer"] = "LegalPlatform.Identity",
                ["JwtSettings:Audience"] = "LegalPlatform.Clients"
            })
            .Build()));

        _identity.WithScopeAsync(async services =>
        {
            var created = await Users(services).CreateAsync(
                new ApplicationUser { UserName = Email, Email = Email, SecurityStamp = Guid.NewGuid().ToString() }, Password);
            created.Succeeded.Should().BeTrue();
            return true;
        }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _identity.Dispose();
        _bus.AssertNothingLeftUnsaved();
    }

    private static UserManager<ApplicationUser> Users(IServiceProvider services) =>
        services.GetRequiredService<UserManager<ApplicationUser>>();

    private async Task<HttpResponseSnapshot> LoginOnAsync(
        IServiceProvider services, string password, string email = Email, IPasswordSignIn? passwordSignIn = null) =>
        await TestHttp.ExecuteAsync(await IdentityEndpoints.LoginAsync(
            new LoginRequest(email, password), TestHttp.NewContext(), passwordSignIn ?? services.GetRequiredService<IPasswordSignIn>(),
            Users(services), services.GetRequiredService<IdentityDbContext>(), _tokens, _audit, NullLoggerFactory.Instance));

    private Task<HttpResponseSnapshot> LoginAsync(string password, string email = Email) =>
        _identity.WithScopeAsync(services => LoginOnAsync(services, password, email));

    /// <summary>Runs <paramref name="between"/> after the password was accepted and before the session is stored.</summary>
    private sealed class Interrupted(IPasswordSignIn inner, Func<Task> between) : IPasswordSignIn
    {
        public async Task<SignInAttempt> SignInAsync(string? email, string? password)
        {
            var attempt = await inner.SignInAsync(email, password);
            await between();
            return attempt;
        }
    }

    private async Task<HttpResponseSnapshot> RefreshOnAsync(IServiceProvider services, string? accessToken, string? refreshToken) =>
        await TestHttp.ExecuteAsync(await IdentityEndpoints.RefreshTokenAsync(
            new RefreshTokenRequest(accessToken!, refreshToken!), TestHttp.NewContext(), Users(services),
            services.GetRequiredService<IdentityDbContext>(), _tokens, _audit, NullLoggerFactory.Instance));

    private Task<HttpResponseSnapshot> RefreshAsync(string? accessToken, string? refreshToken) =>
        _identity.WithScopeAsync(services => RefreshOnAsync(services, accessToken, refreshToken));

    private Task<ApplicationUser> StoredUserAsync() =>
        _identity.WithScopeAsync(async services => (await Users(services).FindByEmailAsync(Email))!);

    private Task ChangeUserAsync(Func<UserManager<ApplicationUser>, ApplicationUser, Task<IdentityResult>> change) =>
        _identity.WithScopeAsync(async services =>
        {
            var users = Users(services);
            (await change(users, (await users.FindByEmailAsync(Email))!)).Succeeded.Should().BeTrue();
            return true;
        });

    private async Task FailAsync(int times)
    {
        for (var i = 0; i < times; i++)
        {
            (await LoginAsync("wrong-password")).StatusCode.Should().Be(401);
        }
    }

    private async Task<(string Access, string Refresh)> SignInAsync()
    {
        var response = await LoginAsync(Password);
        response.StatusCode.Should().Be(200, response.Body);
        return (response.Json.GetProperty("accessToken").GetString()!, response.Json.GetProperty("refreshToken").GetString()!);
    }

    private IEnumerable<string?> FailedLoginReasons() =>
        _bus.Of<AuditLogCreatedIntegrationEvent>().Where(e => e.Action == "Login" && e.Outcome == "Failure").Select(e => e.NewValues);

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_against_the_right_one()
    {
        await FailAsync(5);

        var response = await LoginAsync(Password);

        response.StatusCode.Should().Be(401);
        response.Body.Should().BeEmpty("a locked account must look the same as a wrong password");
        FailedLoginReasons().Last().Should().EndWith("Reason: Account locked");
        (await StoredUserAsync()).LockoutEnd.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task The_fifth_attempt_is_still_checked_and_a_success_clears_the_count()
    {
        await FailAsync(4);
        (await LoginAsync(Password)).StatusCode.Should().Be(200);

        var user = await StoredUserAsync();
        user.AccessFailedCount.Should().Be(0);
        user.LockoutEnd.Should().BeNull();

        // Five more places are available, so four failures still leave one for the right password.
        await FailAsync(4);
        (await LoginAsync(Password)).StatusCode.Should().Be(200);
    }

    [Fact]
    public async Task The_account_opens_again_when_the_lockout_has_passed()
    {
        await FailAsync(5);
        await ChangeUserAsync((users, user) => users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddSeconds(-1)));

        (await LoginAsync(Password)).StatusCode.Should().Be(200);
    }

    [Fact]
    public async Task A_guess_made_from_a_view_that_predates_the_lock_is_never_checked()
    {
        // This is what guesses sent all at once look like: each request read the account before any failure was counted.
        var response = await _identity.WithScopeAsync(async early =>
        {
            await Users(early).FindByEmailAsync(Email);
            await FailAsync(5);
            _bus.AttachTo(early.GetRequiredService<IdentityDbContext>());
            return await LoginOnAsync(early, Password);
        });

        response.StatusCode.Should().Be(401, "the right password must not be tried once the allowed attempts are used up");
        FailedLoginReasons().Last().Should().EndWith("Reason: Account locked");
    }

    [Fact]
    public async Task A_failure_is_counted_even_when_another_was_counted_in_the_meantime()
    {
        await _identity.WithScopeAsync(async early =>
        {
            await Users(early).FindByEmailAsync(Email);
            await FailAsync(1);
            _bus.AttachTo(early.GetRequiredService<IdentityDbContext>());
            return await LoginOnAsync(early, "another-wrong-password");
        });

        (await StoredUserAsync()).AccessFailedCount.Should().Be(2);
    }

    [Fact]
    public async Task An_account_exempted_from_lockout_is_not_locked()
    {
        await ChangeUserAsync((users, user) => users.SetLockoutEnabledAsync(user, false));
        await FailAsync(6);

        (await LoginAsync(Password)).StatusCode.Should().Be(200);
    }

    [Fact]
    public async Task An_unknown_account_gets_the_same_answer_as_a_wrong_password()
    {
        var unknown = await LoginAsync(Password, "nobody@firm.com");
        var wrong = await LoginAsync("wrong-password");

        unknown.StatusCode.Should().Be(wrong.StatusCode).And.Be(401);
        unknown.Body.Should().Be(wrong.Body);
    }

    [Fact]
    public async Task Two_correct_sign_ins_at_the_same_moment_both_succeed()
    {
        var (other, response) = await _identity.WithScopeAsync(async services =>
        {
            HttpResponseSnapshot? meanwhile = null;
            var interrupted = new Interrupted(services.GetRequiredService<IPasswordSignIn>(), async () =>
            {
                meanwhile = await LoginAsync(Password);
                _bus.AttachTo(services.GetRequiredService<IdentityDbContext>());
            });
            var mine = await LoginOnAsync(services, Password, passwordSignIn: interrupted);
            return (meanwhile!, mine);
        });

        other.StatusCode.Should().Be(200, other.Body);
        response.StatusCode.Should().Be(200, response.Body);
        // One session per account: the sign-in that stored last is the one that can be refreshed.
        (await StoredUserAsync()).RefreshToken.Should().Be(response.Json.GetProperty("refreshToken").GetString());
    }

    [Fact]
    public async Task A_refresh_token_works_once_and_does_not_extend_the_session()
    {
        var (access, refresh) = await SignInAsync();
        var expiry = (await StoredUserAsync()).RefreshTokenExpiryTime;

        var first = await RefreshAsync(access, refresh);
        var replay = await RefreshAsync(access, refresh);

        first.StatusCode.Should().Be(200, first.Body);
        first.Json.GetProperty("refreshToken").GetString().Should().NotBe(refresh);
        replay.StatusCode.Should().Be(400);
        (await StoredUserAsync()).RefreshTokenExpiryTime.Should().Be(expiry);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task An_account_with_no_stored_refresh_token_cannot_be_refreshed_without_one(string? presented)
    {
        var (access, _) = await SignInAsync();
        await ChangeUserAsync((users, user) =>
        {
            user.RefreshToken = null;
            user.RefreshTokenExpiryTime = null;
            return users.UpdateAsync(user);
        });

        (await RefreshAsync(access, presented)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task A_session_without_an_expiry_or_past_it_cannot_be_refreshed()
    {
        var (access, refresh) = await SignInAsync();

        foreach (DateTime? expiry in new DateTime?[] { null, DateTime.UtcNow.AddMinutes(-1) })
        {
            await ChangeUserAsync((users, user) =>
            {
                user.RefreshTokenExpiryTime = expiry;
                return users.UpdateAsync(user);
            });

            (await RefreshAsync(access, refresh)).StatusCode.Should().Be(400, $"the expiry is {expiry?.ToString("O") ?? "missing"}");
        }
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("a.b.c")]
    [InlineData("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.bm90LWpzb24.c2ln")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIn0.")]
    public async Task A_bad_access_token_is_refused_without_saying_why(string accessToken)
    {
        var (_, refresh) = await SignInAsync();

        var response = await RefreshAsync(accessToken, refresh);

        response.StatusCode.Should().Be(400);
        response.Json.GetProperty("message").GetString().Should().Be("Invalid refresh token or session expired.");
    }

    [Fact]
    public async Task Of_two_refreshes_with_the_same_token_only_one_succeeds()
    {
        var (access, refresh) = await SignInAsync();

        var (winner, loser) = await _identity.WithScopeAsync(async late =>
        {
            // This request reads the account before the other one replaces the token.
            await Users(late).FindByEmailAsync(Email);
            var first = await RefreshAsync(access, refresh);
            _bus.AttachTo(late.GetRequiredService<IdentityDbContext>());
            return (first, await RefreshOnAsync(late, access, refresh));
        });

        winner.StatusCode.Should().Be(200, winner.Body);
        loser.StatusCode.Should().Be(400);
        // The winner's token is the one that stayed.
        (await StoredUserAsync()).RefreshToken.Should().Be(winner.Json.GetProperty("refreshToken").GetString());
    }
}
