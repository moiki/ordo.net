using Microsoft.EntityFrameworkCore;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

public static class OutboxModelBuilderExtensions
{
    /// <summary>Adds the outbox table and its pending index to a service model.</summary>
    public static ModelBuilder ApplyOutboxMessaging(this ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        return modelBuilder;
    }
}
