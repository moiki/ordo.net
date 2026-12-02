using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ordo.BuildingBlocks.Messaging.Abstractions;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>
/// One relay cycle: lock a pending batch, publish it through the broker port, and commit the row
/// state. Exposed separately from the hosted service so tests can drive a batch deterministically.
/// </summary>
public sealed class OutboxBatchProcessor(
    IServiceScopeFactory scopeFactory,
    IBrokerPublisher brokerPublisher,
    TimeProvider timeProvider,
    IOptions<OutboxOptions> options,
    ILogger<OutboxBatchProcessor> logger)
{
    // docs/messaging.md §5. FOR UPDATE SKIP LOCKED is PostgreSQL 16 syntax; processed_on_utc IS NULL
    // is the source of truth, never an id/timestamp cursor.
    private const string PendingBatchSql = """
        SELECT *
        FROM outbox_messages
        WHERE processed_on_utc IS NULL AND dead_lettered_on_utc IS NULL
        ORDER BY occurred_on_utc
        LIMIT {0}
        FOR UPDATE SKIP LOCKED
        """;

    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        IOutboxDbContext outbox = scope.ServiceProvider.GetRequiredService<IOutboxDbContext>();

        await using IDbContextTransaction transaction =
            await outbox.Database.BeginTransactionAsync(cancellationToken);

        List<OutboxMessage> batch = await outbox.OutboxMessages
            .FromSqlRaw(PendingBatchSql, options.Value.BatchSize)
            .ToListAsync(cancellationToken);

        int published = 0;
        foreach (OutboxMessage message in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                IntegrationEventEnvelope envelope = OutboxMessageFactory.ToEnvelope(message);
                await brokerPublisher.PublishAsync(
                    new OutboundMessage(envelope, message.Payload),
                    cancellationToken);

                // Only after the publisher confirm does the row become processed.
                message.ProcessedOnUtc = timeProvider.GetUtcNow();
                published++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                RecordFailure(message, exception);
            }
        }

        await outbox.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return published;
    }

    private void RecordFailure(OutboxMessage message, Exception exception)
    {
        message.Attempts++;
        message.LastError = $"{exception.GetType().Name}: {exception.Message}";

        if (message.Attempts >= options.Value.MaxAttempts)
        {
            message.DeadLetteredOnUtc = timeProvider.GetUtcNow();
            logger.LogError(
                exception,
                "Outbox message {MessageId} ({Type}) dead-lettered after {Attempts} attempts",
                message.Id,
                message.Type,
                message.Attempts);
            return;
        }

        logger.LogWarning(
            exception,
            "Outbox message {MessageId} ({Type}) publish failed on attempt {Attempt} of {MaxAttempts}",
            message.Id,
            message.Type,
            message.Attempts,
            options.Value.MaxAttempts);
    }
}
