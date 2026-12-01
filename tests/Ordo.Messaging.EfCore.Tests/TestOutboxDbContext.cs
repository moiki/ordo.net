using Microsoft.EntityFrameworkCore;
using Ordo.BuildingBlocks.Messaging.EfCore;

namespace Ordo.Messaging.EfCore.Tests;

internal sealed class TestOutboxDbContext(DbContextOptions<TestOutboxDbContext> options)
    : DbContext(options), IOutboxDbContext
{
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyOutboxMessaging();
}
