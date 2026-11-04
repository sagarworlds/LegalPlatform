using Xunit;
using System.Data.Common;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Persistence;

namespace ServiceEndpoints.Tests;

public class DatabaseMigrationExtensionsTests : IDisposable
{
    // A named in-memory database that lives as long as this connection stays open, so the context can be created
    // (and migrated) in several scopes and still see the same database.
    private readonly SqliteConnection _keepAlive = new("Data Source=migration-tests;Mode=Memory;Cache=Shared");

    public DatabaseMigrationExtensionsTests() => _keepAlive.Open();

    public void Dispose() => _keepAlive.Dispose();

    private ServiceProvider Services(string connectionString) =>
        new ServiceCollection()
            .AddLogging()
            .AddDbContext<SampleContext>(options => options
                .UseSqlite(connectionString)
                // The sample has a hand-written migration and no model snapshot, which EF would otherwise reject.
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)))
            .BuildServiceProvider();

    private ServiceProvider ServicesWith(string connectionString, string? migrateOnStartup)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(migrateOnStartup is null
                ? []
                : new Dictionary<string, string?> { [DatabaseMigrationExtensions.MigrateOnStartupSetting] = migrateOnStartup })
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddDbContext<SampleContext>(options => options
                .UseSqlite(connectionString)
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)))
            .BuildServiceProvider();
    }

    private static async Task<List<string>> TablesAsync(ServiceProvider services)
    {
        using var scope = services.CreateScope();
        var connection = scope.ServiceProvider.GetRequiredService<SampleContext>().Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select name from sqlite_master where type = 'table' and name not like 'sqlite_%'";
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    [Fact]
    public async Task A_new_database_gets_its_schema()
    {
        await using var services = Services(_keepAlive.ConnectionString);

        await services.MigrateDatabaseAsync<SampleContext>();

        (await TablesAsync(services)).Should().Contain(["Widgets", "__EFMigrationsHistory"]);
    }

    [Fact]
    public async Task Migrating_again_changes_nothing_and_is_not_an_error()
    {
        await using var services = Services(_keepAlive.ConnectionString);
        await services.MigrateDatabaseAsync<SampleContext>();

        var again = async () => await services.MigrateDatabaseAsync<SampleContext>();

        await again.Should().NotThrowAsync();
        using var scope = services.CreateScope();
        var applied = await scope.ServiceProvider.GetRequiredService<SampleContext>().Database.GetAppliedMigrationsAsync();
        applied.Should().ContainSingle().Which.Should().Be("20260101000000_CreateWidgets");
    }

    [Fact]
    public async Task A_database_that_cannot_be_reached_stops_startup_with_an_error_naming_the_context()
    {
        await using var services = Services("Data Source=/no/such/directory/db.sqlite;Mode=ReadOnly");

        var migrate = async () => await services.MigrateDatabaseAsync<SampleContext>();

        var failure = (await migrate.Should().ThrowAsync<DatabaseMigrationException>()).Which;
        failure.Message.Should().Contain("SampleContext");
        failure.InnerException.Should().BeAssignableTo<DbException>("the cause is kept for the log");
    }

    [Fact]
    public async Task Migration_can_be_switched_off_for_deployments_that_migrate_in_a_separate_step()
    {
        // The database is not even contacted, so a path that cannot be opened does not matter.
        await using var services = ServicesWith("Data Source=/no/such/directory/db.sqlite;Mode=ReadOnly", migrateOnStartup: "false");

        var migrate = async () => await services.MigrateDatabaseAsync<SampleContext>();

        await migrate.Should().NotThrowAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("true")]
    [InlineData("TRUE")]
    public async Task Migration_is_on_unless_the_setting_says_false(string? setting)
    {
        await using var services = ServicesWith(_keepAlive.ConnectionString, setting);

        await services.MigrateDatabaseAsync<SampleContext>();

        (await TablesAsync(services)).Should().Contain("Widgets");
    }

    [Fact]
    public async Task A_setting_that_is_not_true_or_false_is_an_error_not_a_guess()
    {
        // "fasle" quietly migrating would be the opposite of what the operator meant.
        await using var services = ServicesWith(_keepAlive.ConnectionString, "fasle");

        var migrate = async () => await services.MigrateDatabaseAsync<SampleContext>();

        (await migrate.Should().ThrowAsync<InvalidOperationException>()).Which.Message
            .Should().Contain(DatabaseMigrationExtensions.MigrateOnStartupSetting).And.Contain("fasle");
    }

    [Fact]
    public void A_database_made_by_EnsureCreated_is_explained_not_just_reported()
    {
        var message = DatabaseMigrationExtensions.DescribeFailure("CaseDbContext", new FakeDbException("relation \"Cases\" already exists", sqlState: "42P07"));

        message.Should().Contain("CaseDbContext").And.Contain("already exists")
            .And.Contain("EnsureCreated").And.Contain("Drop that database once");
    }

    [Fact]
    public void Other_failures_are_reported_as_they_are()
    {
        var message = DatabaseMigrationExtensions.DescribeFailure("CaseDbContext", new FakeDbException("connection refused", sqlState: "08006"));

        message.Should().Be("Could not migrate the CaseDbContext database: connection refused");
    }

    private sealed class FakeDbException(string message, string? sqlState) : DbException(message)
    {
        public override string? SqlState { get; } = sqlState;
    }

    public sealed class SampleContext(DbContextOptions<SampleContext> options) : DbContext(options);

    [DbContext(typeof(SampleContext))]
    [Migration("20260101000000_CreateWidgets")]
    public sealed class CreateWidgets : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.CreateTable(
                name: "Widgets",
                columns: table => new { Id = table.Column<int>(nullable: false) },
                constraints: table => table.PrimaryKey("PK_Widgets", widget => widget.Id));
    }
}
