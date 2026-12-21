using EventBus;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuditService.Domain;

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

        // Outbox/inbox tables for reliable messaging (see EventBus.Extensions.AddEventBus<TDbContext>).
        modelBuilder.AddEventBusOutbox();

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("AuditLogs");
        });
    }

    public override int SaveChanges()
    {
        PreventModifications();
        return base.SaveChanges();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PreventModifications();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        PreventModifications();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PreventModifications();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Only audit records are append-only. The messaging outbox and inbox tables that share this context are updated and
    /// pruned by design (delivery state, redelivery tracking), so a guard over every entity would break messaging.
    /// </summary>
    private void PreventModifications()
    {
        var entries = ChangeTracker.Entries<AuditLog>()
            .Where(e => e.State == EntityState.Modified || e.State == EntityState.Deleted);

        if (entries.Any())
        {
            throw new InvalidOperationException("Audit trail is immutable and append-only. Updates and deletions are strictly prohibited.");
        }
    }
}
