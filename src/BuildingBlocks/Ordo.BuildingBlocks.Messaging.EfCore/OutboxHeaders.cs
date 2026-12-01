using System.Text.Json.Serialization;

namespace Ordo.BuildingBlocks.Messaging.EfCore;

/// <summary>Broker-neutral metadata stored as JSON in the outbox <c>headers</c> column.</summary>
internal sealed record OutboxHeaders(
    [property: JsonPropertyName("correlation_id")] Guid CorrelationId,
    [property: JsonPropertyName("causation_id")] Guid? CausationId,
    [property: JsonPropertyName("traceparent")] string? TraceParent,
    [property: JsonPropertyName("partition_key")] string PartitionKey);
