using Microsoft.EntityFrameworkCore;
using NotificationService.Domain;

namespace NotificationService.Infrastructure;

public class NotificationDbContext : DbContext
{
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRead> NotificationReads => Set<NotificationRead>();

    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("Notifications");

            entity.HasIndex(x => new { x.SourceEventId, x.Channel })
                .IsUnique()
                .HasFilter("\"SourceEventId\" IS NOT NULL");

            entity.HasIndex(x => new { x.TenantId, x.UserId });
        });

        modelBuilder.Entity<NotificationRead>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("NotificationReads");

            entity.HasIndex(x => new { x.NotificationId, x.UserId })
                .IsUnique();

            entity.HasOne<Notification>()
                .WithMany()
                .HasForeignKey(x => x.NotificationId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
