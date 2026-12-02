using System.Text.Json;
using Ordo.BuildingBlocks.Messaging.Abstractions;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

internal static class OutboxMessageFactory
{
    public static OutboxMessage Create(IntegrationEventEnvelope envelope, string payload) =>
        new()
        {
            Id = envelope.MessageId,
            Type = envelope.Type,
            Payload = payload,
            Headers = JsonSerializer.Serialize(
                new OutboxHeaders(
                    envelope.CorrelationId,
                    envelope.CausationId,
                    envelope.TraceParent,
                    envelope.PartitionKey),
                MessagingJson.Options),
            OccurredOnUtc = envelope.OccurredOnUtc
        };

    /// <summary>
    /// Rebuilds the broker envelope from the row. The stored traceparent travels in the headers again,
    /// which keeps the producer trace context visible to consumers.
    /// </summary>
    public static IntegrationEventEnvelope ToEnvelope(OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.Headers is null)
        {
            throw new InvalidOperationException($"Outbox message {message.Id} has no headers.");
        }

        OutboxHeaders headers = JsonSerializer.Deserialize<OutboxHeaders>(message.Headers, MessagingJson.Options)
            ?? throw new InvalidOperationException($"Outbox message {message.Id} has invalid headers.");

        return new IntegrationEventEnvelope(
            message.Id,
            message.Type,
            message.OccurredOnUtc,
            headers.CorrelationId,
            headers.CausationId,
            headers.TraceParent,
            headers.PartitionKey);
    }
}
