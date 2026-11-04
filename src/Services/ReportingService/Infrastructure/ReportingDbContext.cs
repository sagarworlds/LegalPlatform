using EventBus;
using Microsoft.EntityFrameworkCore;
using ReportingService.Domain;

namespace ReportingService.Infrastructure;

public class ReportingDbContext : DbContext
{
    public DbSet<MetricAggregate> MetricAggregates => Set<MetricAggregate>();

    public ReportingDbContext(DbContextOptions<ReportingDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Outbox/inbox tables for reliable messaging (see EventBus.Extensions.AddEventBus<TDbContext>).
        modelBuilder.AddEventBusOutbox();

        modelBuilder.Entity<MetricAggregate>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.ToTable("MetricAggregates");
        });
    }
}
