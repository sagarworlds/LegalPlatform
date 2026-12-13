using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DocumentService.Infrastructure;

/// <summary>
/// Used only by `dotnet ef` at design time. At runtime the context comes from
/// AddNpgsqlDbContext, which resolves its connection string from the host environment.
/// </summary>
public class DocumentDbContextFactory : IDesignTimeDbContextFactory<DocumentDbContext>
{
    public DocumentDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__document-db")
            ?? "Host=localhost;Port=5432;Database=document_db;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<DocumentDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new DocumentDbContext(options);
    }
}
