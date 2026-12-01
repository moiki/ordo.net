# 0007. Pass message context to integration event handlers

- Status: Accepted
- Date: 2026-11-27
- Accepted: 2026-12-01

## Context

ADR 0006 moved integration event metadata to broker headers and marked `EventId`,
`OccurredAtUtc`, `EventType`, and `PartitionKey` as `[JsonIgnore]` on concrete
records. The RabbitMQ consumer builds an `IntegrationEventEnvelope` from AMQP
headers, but dispatches the handler with the body-deserialized `IIntegrationEvent`.
Because metadata is not in the JSON body, handlers observe default values for
`EventId` and `OccurredAtUtc`.

Phase 2 requires Inbox idempotency keyed by `message_id`. Handlers and
application code need a reliable, broker-agnostic way to access message identity
and tracing metadata without reading AMQP headers or depending on transport
details.

## Decision

Introduce a broker-agnostic `MessageContext` value object in
`Ordo.BuildingBlocks.Messaging.Abstractions` containing:

- `MessageId` (`Guid`, from `message_id` / event id)
- `OccurredAtUtc` (`DateTimeOffset`)
- `CorrelationId` (`Guid?`)
- `CausationId` (`Guid?`)
- `TraceParent` (`string?`)

Change the handler contract to:

```csharp
Task HandleAsync(TIntegrationEvent integrationEvent, MessageContext context, CancellationToken cancellationToken);
```

Remove `EventId` and `OccurredAtUtc` from `IIntegrationEvent`. Keep only
`EventType` and `PartitionKey` as contract/routing metadata declared by the event.

Adapters (RabbitMQ now, Kafka later) construct `MessageContext` from transport
headers/envelope and pass it to handlers. The JSON body remains business payload
only.

## Alternatives considered

1. **Copy header values into the deserialized event before dispatch.**
   - Pros: minimal handler signature change.
   - Cons: mutates/patches payload objects; awkward for immutable records; mixes
     transport metadata into payload contracts; easy to misuse.

2. **Pass the full `IntegrationEventEnvelope` to handlers.**
   - Pros: no new type; all metadata available.
   - Cons: envelope includes transport/body coupling and is heavier than needed;
     pushes adapter-shaped concern into application handlers.

3. **Keep `EventId`/`OccurredAtUtc` on `IIntegrationEvent` and duplicate in headers.**
   - Pros: handlers can read the event directly.
   - Cons: contradicts ADR 0006 body/header separation; duplicates source of truth;
     risks drift between body and headers.

## Consequences

- Positive: handlers get reliable identity/tracing metadata; clear separation of
  business payload vs message metadata; Inbox can key on `MessageContext.MessageId`;
  transport adapters remain responsible for header mapping.
- Positive: simplifies event records to contract metadata (`EventType`,
  `PartitionKey`) plus payload.
- Negative: breaking change to `IIntegrationEvent` and all handlers/tests;
  requires coordinated update across Contracts, abstractions, adapters, consumers,
  and tests.
- Negative: handlers needing causation/correlation must take an extra parameter.
- Phase 2 Inbox impact: Inbox dedupe should use `MessageContext.MessageId` and
  store processing outcome by that id; do not rely on body fields. Implementation
  must update consumer dispatch before Inbox is relied upon.
- If accepted, ADR 0006 should be referenced/supplemented by this decision rather
  than silently rewritten.
