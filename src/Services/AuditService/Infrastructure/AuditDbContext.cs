using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuditService.Domain;
using Microsoft.EntityFrameworkCore;

namespace AuditService.Infrastructure;

public class AuditDbContext : DbContext
{
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public AuditDbContext(DbContextOptions<AuditDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("AuditLogs");

            entity.HasIndex(x => x.SourceEventId)
                .IsUnique()
                .HasFilter("\"SourceEventId\" IS NOT NULL");

            entity.HasIndex(x => new { x.TenantId, x.Timestamp });
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PreventModifications();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PreventModifications();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void PreventModifications()
    {
        var entries = ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Modified || e.State == EntityState.Deleted);

        if (entries.Any())
        {
            throw new InvalidOperationException("Audit trail is immutable and append-only. Updates and deletions are strictly prohibited.");
        }
    }
}
