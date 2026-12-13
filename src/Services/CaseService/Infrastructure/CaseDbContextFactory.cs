using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CaseService.Infrastructure;

/// <summary>
/// Used only by `dotnet ef` at design time. At runtime the context comes from
/// AddNpgsqlDbContext, which resolves its connection string from the host environment.
/// </summary>
public class CaseDbContextFactory : IDesignTimeDbContextFactory<CaseDbContext>
{
    public CaseDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__case-db")
            ?? "Host=localhost;Port=5432;Database=case_db;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new CaseDbContext(options);
    }
}
