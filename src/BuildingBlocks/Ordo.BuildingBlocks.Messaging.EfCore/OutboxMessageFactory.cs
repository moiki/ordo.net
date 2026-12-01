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
}
