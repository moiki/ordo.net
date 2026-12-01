using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>
/// The surface each service DbContext exposes to the outbox. Keeping it here lets the publisher and
/// the relay stay independent from the service infrastructure projects.
/// </summary>
public interface IOutboxDbContext
{
    DbSet<OutboxMessage> OutboxMessages { get; }

    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
