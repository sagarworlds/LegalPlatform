using FluentAssertions;
using NotificationService.Domain;
using NotificationService.Endpoints;
using NotificationService.Infrastructure;
using ServiceDefaults.Security;
using ServiceEndpoints.Tests.Support;
using Xunit;

namespace ServiceEndpoints.Tests;

public sealed class NotificationEndpointsTests : IDisposable
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private readonly SqliteDatabase<NotificationDbContext> _database = new();

    public void Dispose() => _database.Dispose();

    /// <param name="addressee">Guid.Empty for a notice about the firm's work, addressed to nobody in particular.</param>
    private async Task<Guid> AddAsync(Guid addressee, string subject)
    {
        using var db = _database.NewContext();
        var notification = new Notification(Guid.NewGuid(), Tenant, addressee, "InApp", subject, "message", "Normal");
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        return notification.Id;
    }

    private async Task<IEnumerable<string?>> SubjectsAsync(UserContext user)
    {
        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await NotificationEndpoints.GetNotificationsAsync(null, null, user, db));
        return response.Json.EnumerateArray().Select(n => n.GetProperty("subject").GetString()).ToList();
    }

    private async Task<int> MarkReadAsync(UserContext user, Guid id)
    {
        using var db = _database.NewContext();
        return (await TestHttp.ExecuteAsync(await NotificationEndpoints.MarkAsReadAsync(id, user, db))).StatusCode;
    }

    [Theory]
    [InlineData(Roles.Attorney)]
    [InlineData(Roles.ComplianceOfficer)]
    public async Task Staff_and_compliance_officers_get_their_own_and_the_internal_notices(string role)
    {
        var user = TestUsers.Create(Tenant, role);
        await AddAsync(user.UserId, "Yours");
        await AddAsync(Guid.Empty, "Internal");
        await AddAsync(Guid.NewGuid(), "Someone else's");

        (await SubjectsAsync(user)).Should().BeEquivalentTo("Yours", "Internal");
    }

    [Theory]
    [InlineData(Roles.Client)]
    [InlineData(Roles.SecurityAuditor)]
    [InlineData(Roles.User)]
    public async Task Others_get_only_what_is_addressed_to_them(string role)
    {
        var user = TestUsers.Create(Tenant, role);
        await AddAsync(user.UserId, "Yours");
        var internalNotice = await AddAsync(Guid.Empty, "Internal");

        (await SubjectsAsync(user)).Should().Equal("Yours");
        (await MarkReadAsync(user, internalNotice)).Should().Be(404);
    }

    private async Task<int> UnreadCountAsync(UserContext user)
    {
        using var db = _database.NewContext();
        var response = await TestHttp.ExecuteAsync(await NotificationEndpoints.GetUnreadCountAsync(user, db));
        return response.Json.GetProperty("count").GetInt32();
    }

    [Fact]
    public async Task The_list_comes_in_pages_newest_first()
    {
        var user = TestUsers.Create(Tenant, Roles.Attorney);
        foreach (var subject in new[] { "Oldest", "Middle", "Newest" })
        {
            await AddAsync(user.UserId, subject);
        }

        using var db = _database.NewContext();
        var second = await TestHttp.ExecuteAsync(await NotificationEndpoints.GetNotificationsAsync(2, 2, user, db));

        second.Json.EnumerateArray().Select(n => n.GetProperty("subject").GetString()).Should().Equal("Oldest");
    }

    [Fact]
    public async Task The_unread_count_covers_every_page_and_only_what_the_caller_may_see()
    {
        var client = TestUsers.Create(Tenant, Roles.Client);
        for (var i = 0; i < 25; i++)
        {
            await AddAsync(client.UserId, $"Yours {i}");
        }

        await AddAsync(Guid.Empty, "Internal");
        await AddAsync(Guid.NewGuid(), "Someone else's");
        await MarkReadAsync(client, await AddAsync(client.UserId, "Already read"));

        (await UnreadCountAsync(client)).Should().Be(25);
    }

    [Fact]
    public async Task Ones_own_notice_can_be_marked_as_read()
    {
        var client = TestUsers.Create(Tenant, Roles.Client);
        var id = await AddAsync(client.UserId, "Yours");

        (await MarkReadAsync(client, id)).Should().Be(200);
    }
}
