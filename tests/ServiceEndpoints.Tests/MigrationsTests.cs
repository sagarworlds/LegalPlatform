using Xunit;
using AuditService.Infrastructure;
using CaseService.Infrastructure;
using DocumentService.Infrastructure;
using FluentAssertions;
using IdentityService.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NotificationService.Infrastructure;
using OrganizationService.Infrastructure;
using ReportingService.Infrastructure;
using UserService.Infrastructure;
using WorkflowService.Infrastructure;

namespace ServiceEndpoints.Tests;

/// <summary>
/// The services create their schema from the migrations compiled into them. These tests catch the mistake that would
/// otherwise only show up in a deployment: changing an entity or its mapping without adding a migration.
/// They use the PostgreSQL provider because that is what the migrations were generated for; no server is contacted.
/// </summary>
public class MigrationsTests
{
    public static TheoryData<Type> DbContexts => new()
    {
        typeof(AuditDbContext),
        typeof(CaseDbContext),
        typeof(DocumentDbContext),
        typeof(IdentityDbContext),
        typeof(NotificationDbContext),
        typeof(OrganizationDbContext),
        typeof(ReportingDbContext),
        typeof(UserDbContext),
        typeof(WorkflowDbContext),
    };

    private static DbContext Create(Type contextType)
    {
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
        builder.UseNpgsql("Host=localhost;Database=never_contacted;Username=x;Password=x");

        return (DbContext)Activator.CreateInstance(contextType, builder.Options)!;
    }

    [Fact]
    public void Every_service_database_is_covered_by_this_test()
    {
        // A tenth service database that is not added to DbContexts would go unchecked.
        var contextsInServices = typeof(CaseDbContext).Assembly.GetTypes().Concat(typeof(IdentityDbContext).Assembly.GetTypes())
            .Concat(typeof(AuditDbContext).Assembly.GetTypes()).Concat(typeof(DocumentDbContext).Assembly.GetTypes())
            .Concat(typeof(NotificationDbContext).Assembly.GetTypes()).Concat(typeof(OrganizationDbContext).Assembly.GetTypes())
            .Concat(typeof(ReportingDbContext).Assembly.GetTypes()).Concat(typeof(UserDbContext).Assembly.GetTypes())
            .Concat(typeof(WorkflowDbContext).Assembly.GetTypes())
            .Where(t => typeof(DbContext).IsAssignableFrom(t) && !t.IsAbstract && t.IsPublic && t.Namespace?.EndsWith(".Infrastructure") == true)
            .ToList();

        DbContexts.Select(row => (Type)row[0]!).Should().BeEquivalentTo(contextsInServices);
    }

    [Theory]
    [MemberData(nameof(DbContexts))]
    public void The_service_has_a_migration_to_create_its_schema(Type contextType)
    {
        using var context = Create(contextType);

        context.Database.GetMigrations().Should().NotBeEmpty($"{contextType.Name} must create its schema through migrations");
    }

    [Theory]
    [MemberData(nameof(DbContexts))]
    public void The_migrations_match_the_current_model(Type contextType)
    {
        using var context = Create(contextType);

        context.Database.HasPendingModelChanges().Should().BeFalse(
            $"{contextType.Name}'s model has changed since its last migration. Add one: " +
            "dotnet ef migrations add <Name> --project <service project> --startup-project <service project> (see the README).");
    }
}
