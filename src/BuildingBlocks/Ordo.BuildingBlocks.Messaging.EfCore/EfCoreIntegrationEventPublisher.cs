using System.Diagnostics;
using Ordo.BuildingBlocks.Messaging.Abstractions;
using Ordo.Contracts;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>
/// Phase 2 publisher: adds an outbox row to the current DbContext so the business change and the
/// event commit in one transaction. The outbox relay is the only component that talks to the broker.
/// </summary>
public sealed class EfCoreIntegrationEventPublisher(IOutboxDbContext outbox) : IIntegrationEventPublisher
{
    public Task PublishAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The aggregate id is the saga correlation id in Phase 2, as in Phase 1.
        Guid correlationId = Guid.TryParse(integrationEvent.PartitionKey, out Guid parsed)
            ? parsed
            : integrationEvent.EventId;

        var envelope = IntegrationEventEnvelope.From(
            integrationEvent,
            correlationId,
            traceParent: Activity.Current?.Id);

        outbox.OutboxMessages.Add(OutboxMessageFactory.Create(envelope, MessagingJson.Serialize(integrationEvent)));
        return Task.CompletedTask;
    }
}
