using EventBus;
using Microsoft.EntityFrameworkCore;
using UserService.Domain;

namespace UserService.Infrastructure;

public class UserDbContext : DbContext
{
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();

    public UserDbContext(DbContextOptions<UserDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Outbox/inbox tables for reliable messaging (see EventBus.Extensions.AddEventBus<TDbContext>).
        modelBuilder.AddEventBusOutbox();

        modelBuilder.Entity<UserProfile>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("UserProfiles");
        });
    }
}
