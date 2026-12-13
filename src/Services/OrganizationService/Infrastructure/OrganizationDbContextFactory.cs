using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrganizationService.Infrastructure;

/// <summary>
/// Used only by `dotnet ef` at design time. At runtime the context comes from
/// AddNpgsqlDbContext, which resolves its connection string from the host environment.
/// </summary>
public class OrganizationDbContextFactory : IDesignTimeDbContextFactory<OrganizationDbContext>
{
    public OrganizationDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__organization-db")
            ?? "Host=localhost;Port=5432;Database=organization_db;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<OrganizationDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new OrganizationDbContext(options);
    }
}
