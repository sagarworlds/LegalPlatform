using EventBus;
using Microsoft.EntityFrameworkCore;
using NotificationService.Domain;

namespace NotificationService.Infrastructure;

public class NotificationDbContext : DbContext
{
    public DbSet<Notification> Notifications => Set<Notification>();

    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Outbox/inbox tables for reliable messaging (see EventBus.Extensions.AddEventBus<TDbContext>).
        modelBuilder.AddEventBusOutbox();

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("Notifications");

            // The list and the unread count: one organization's notices, newest first.
            entity.HasIndex(x => new { x.TenantId, x.CreatedDate });
        });
    }
}
