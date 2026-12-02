using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>Deletes processed rows once they are older than the configured retention age.</summary>
public sealed class OutboxRetentionProcessor(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<OutboxOptions> options,
    ILogger<OutboxRetentionProcessor> logger)
{
    public async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset cutoff = timeProvider.GetUtcNow() - options.Value.RetentionAge;

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        IOutboxDbContext outbox = scope.ServiceProvider.GetRequiredService<IOutboxDbContext>();

        int deleted = await outbox.OutboxMessages
            .Where(message => message.ProcessedOnUtc != null && message.ProcessedOnUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted > 0)
        {
            logger.LogInformation(
                "Deleted {Count} processed outbox messages older than {Cutoff}",
                deleted,
                cutoff);
        }

        return deleted;
    }
}
