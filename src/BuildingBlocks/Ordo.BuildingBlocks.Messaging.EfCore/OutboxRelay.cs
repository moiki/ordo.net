using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>Polling publisher. The batch logic lives in <see cref="OutboxBatchProcessor"/>.</summary>
public sealed class OutboxRelay(
    OutboxBatchProcessor processor,
    IOptions<OutboxOptions> options,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the host finish starting before the first database round-trip.
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int published = await processor.ProcessBatchAsync(stoppingToken);
                if (published == 0)
                {
                    await Task.Delay(options.Value.PollInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Outbox relay cycle failed; retrying after {PollInterval}",
                    options.Value.PollInterval);
                await DelayAfterFailureAsync(stoppingToken);
            }
        }
    }

    private async Task DelayAfterFailureAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(options.Value.PollInterval, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown: the current batch has already been rolled back by the processor.
        }
    }
}
