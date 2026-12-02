using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ordo.BuildingBlocks.Messaging.Abstractions;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers the outbox implementation of <see cref="IIntegrationEventPublisher"/> for a service.
    /// The service composition root chooses this explicitly instead of the RabbitMQ adapter.
    /// </summary>
    public static IServiceCollection AddOutboxPublisher<TContext>(this IServiceCollection services)
        where TContext : DbContext, IOutboxDbContext
    {
        services.AddScoped<IOutboxDbContext>(provider => provider.GetRequiredService<TContext>());
        services.AddScoped<IIntegrationEventPublisher, EfCoreIntegrationEventPublisher>();
        return services;
    }

    /// <summary>Registers the polling relay and the retention job for the service's outbox.</summary>
    public static IServiceCollection AddOutboxRelay(
        this IServiceCollection services,
        Action<OutboxOptions>? configure = null)
    {
        OptionsBuilder<OutboxOptions> options = services.AddOptions<OutboxOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options
            .Validate(value => value.BatchSize > 0, "Outbox:BatchSize must be greater than zero.")
            .Validate(value => value.PollInterval > TimeSpan.Zero, "Outbox:PollInterval must be positive.")
            .Validate(value => value.MaxAttempts > 0, "Outbox:MaxAttempts must be greater than zero.")
            .Validate(value => value.RetentionAge > TimeSpan.Zero, "Outbox:RetentionAge must be positive.")
            .Validate(value => value.RetentionInterval > TimeSpan.Zero, "Outbox:RetentionInterval must be positive.")
            .ValidateOnStart();

        services.AddSingleton<OutboxBatchProcessor>();
        services.AddSingleton<OutboxRetentionProcessor>();
        services.AddHostedService<OutboxRelay>();
        services.AddHostedService<OutboxRetentionService>();
        return services;
    }
}
