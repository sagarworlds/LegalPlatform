using FluentAssertions;
using IdentityService.Domain;
using IdentityService.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Persistence;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>
/// What each service does with its database when it starts. The fixture supplies connection strings that point at nothing,
/// so a service that tries to migrate fails to start, which is how these tests see that it tried.
/// </summary>
public sealed class ServiceStartupTests : IClassFixture<ServiceHostFixture>
{
    /// <summary>Starts the real service host in Production with startup migration explicitly on.</summary>
    private static WebApplicationFactory<TEntry> MigratingHost<TEntry>() where TEntry : class =>
        new WebApplicationFactory<TEntry>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { [DatabaseMigrationExtensions.MigrateOnStartupSetting] = "true" })));

    private static void AttemptStart<TEntry>() where TEntry : class
    {
        using var factory = MigratingHost<TEntry>();
        using var client = factory.CreateClient();
    }

    public static TheoryData<string> DatabaseServices => new()
    {
        "Audit", "Case", "Document", "Identity", "Notification", "Organization", "Reporting", "User", "Workflow",
    };

    [Theory]
    [MemberData(nameof(DatabaseServices))]
    public void A_service_migrates_its_database_when_it_starts_whatever_the_environment(string service)
    {
        // Production, where EnsureCreated used to create nothing at all.
        Action start = service switch
        {
            "Audit" => AttemptStart<AuditService.Domain.AuditLog>,
            "Case" => AttemptStart<CaseService.Domain.Case>,
            "Document" => AttemptStart<DocumentService.Domain.Document>,
            "Identity" => AttemptStart<ApplicationUser>,
            "Notification" => AttemptStart<NotificationService.Domain.Notification>,
            "Organization" => AttemptStart<OrganizationService.Domain.Organization>,
            "Reporting" => AttemptStart<ReportingService.Domain.MetricAggregate>,
            "User" => AttemptStart<UserService.Domain.UserProfile>,
            "Workflow" => AttemptStart<WorkflowService.Domain.WorkflowTemplate>,
            _ => throw new ArgumentOutOfRangeException(nameof(service), service, "Unknown service"),
        };

        start.Should().Throw<DatabaseMigrationException>().Which.Message
            .Should().Contain("DbContext", "the error names the database that could not be migrated");
    }

    [Fact]
    public void Identity_seeds_its_roles_in_every_environment_not_only_in_Development()
    {
        var seeder = new RecordingSeeder();
        using var factory = new WebApplicationFactory<ApplicationUser>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IIdentityDataSeeder>(seeder))));

        using var client = factory.CreateClient();

        seeder.Calls.Should().Be(1);
    }

    private sealed class RecordingSeeder : IIdentityDataSeeder
    {
        public int Calls { get; private set; }

        public Task SeedAsync()
        {
            Calls++;
            return Task.CompletedTask;
        }
    }
}
