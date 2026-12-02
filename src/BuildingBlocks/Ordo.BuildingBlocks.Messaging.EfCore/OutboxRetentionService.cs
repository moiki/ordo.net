using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>Periodic retention job. The query lives in <see cref="OutboxRetentionProcessor"/>.</summary>
public sealed class OutboxRetentionService(
    OutboxRetentionProcessor processor,
    IOptions<OutboxOptions> options,
    ILogger<OutboxRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await processor.PurgeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox retention cycle failed");
            }

            try
            {
                await Task.Delay(options.Value.RetentionInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
