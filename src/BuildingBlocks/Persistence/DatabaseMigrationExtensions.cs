using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Persistence;

/// <summary>Applies a service's EF Core migrations when the service starts.</summary>
public static class DatabaseMigrationExtensions
{
    /// <summary>
    /// Configuration key that switches the startup migration off (<c>false</c>) for deployments that migrate the database in
    /// a separate release step. Anything other than true or false is rejected. Default: on.
    /// </summary>
    public const string MigrateOnStartupSetting = "Database:MigrateOnStartup";

    /// <summary>The SQLSTATE PostgreSQL reports when a table or index to be created already exists (duplicate_table).</summary>
    internal const string DuplicateObjectSqlState = "42P07";

    /// <summary>
    /// Brings the database behind <typeparamref name="TDbContext"/> up to date with the migrations compiled into the
    /// service, creating the database and its schema on first start and applying only what is missing afterwards.
    /// Runs in every environment: <c>EnsureCreated</c>, which this replaces, created nothing outside Development and never
    /// changes an existing database. EF Core takes a lock while migrating, so several instances starting together are safe.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="MigrateOnStartupSetting"/> is set to something other than true or false.</exception>
    /// <exception cref="DatabaseMigrationException">
    /// The database could not be migrated (it is unreachable, rejected a statement, or was created without migrations).
    /// The service must not start serving against a schema it could not bring up to date.
    /// </exception>
    public static async Task MigrateDatabaseAsync<TDbContext>(this IServiceProvider services, CancellationToken cancellationToken = default)
        where TDbContext : DbContext
    {
        using var scope = services.CreateScope();
        var contextName = typeof(TDbContext).Name;
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger($"Persistence.Migrations.{contextName}");

        if (!IsEnabled(scope.ServiceProvider.GetService<IConfiguration>()))
        {
            logger.LogInformation("{Context}: migration on startup is switched off ({Setting}=false); the database must be migrated separately.", contextName, MigrateOnStartupSetting);
            return;
        }

        var database = scope.ServiceProvider.GetRequiredService<TDbContext>().Database;

        try
        {
            var pending = (await database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            if (pending.Count == 0)
            {
                logger.LogInformation("{Context}: database is up to date.", contextName);
                return;
            }

            logger.LogInformation("{Context}: applying {Count} migration(s): {Migrations}", contextName, pending.Count, string.Join(", ", pending));
            await database.MigrateAsync(cancellationToken);
            logger.LogInformation("{Context}: migrations applied.", contextName);
        }
        catch (DbException ex)
        {
            logger.LogCritical(ex, "{Context}: could not migrate the database.", contextName);
            throw new DatabaseMigrationException(DescribeFailure(contextName, ex), ex);
        }
    }

    /// <summary>Whether to migrate at startup: on unless <see cref="MigrateOnStartupSetting"/> says <c>false</c>.</summary>
    /// <exception cref="InvalidOperationException">The setting has a value that is not true or false.</exception>
    internal static bool IsEnabled(IConfiguration? configuration)
    {
        var setting = configuration?[MigrateOnStartupSetting];

        if (string.IsNullOrWhiteSpace(setting))
        {
            return true;
        }

        return bool.TryParse(setting, out var enabled)
            ? enabled
            : throw new InvalidOperationException($"{MigrateOnStartupSetting} must be true or false, but it is '{setting}'.");
    }

    /// <summary>Explains a failed migration, pointing at the likely cause when it is a known one.</summary>
    internal static string DescribeFailure(string contextName, DbException failure)
    {
        var message = $"Could not migrate the {contextName} database: {failure.Message}";

        return failure.SqlState == DuplicateObjectSqlState
            ? message + " The database already has tables but no migration history, which happens when an earlier build " +
              "created it with EnsureCreated. Drop that database once and start the service again to let migrations create it."
            : message;
    }
}
