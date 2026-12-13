using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ReportingService.Infrastructure;

/// <summary>
/// Used only by `dotnet ef` at design time. At runtime the context comes from
/// AddNpgsqlDbContext, which resolves its connection string from the host environment.
/// </summary>
public class ReportingDbContextFactory : IDesignTimeDbContextFactory<ReportingDbContext>
{
    public ReportingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__reporting-db")
            ?? "Host=localhost;Port=5432;Database=reporting_db;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<ReportingDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new ReportingDbContext(options);
    }
}
