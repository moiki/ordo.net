# 0008. Phase 2 reliability design: outbox, inbox, retries and idempotency

- Status: Accepted
- Date: 2026-12-01
- Accepted: 2026-12-01

## Context

Phase 1 publishes integration events **after** the business commit. A crash or broker outage between `SaveChangesAsync` and `PublishAsync` loses the event (intentional dual-write, documented in `docs/reports/phase-1-final-2026-12-01.md` §3). Consumers are idempotent only by natural application logic, permanent failures are dropped with `nack(requeue: false)`, and transient failures are requeued immediately with no backoff or parking lot. There is no `Idempotency-Key` support on `POST /orders`.

`docs/roadmap.md` Phase 2 requires an outbox, an inbox, retry queues, a parking-lot DLQ and idempotency keys. The working plan `.opencode/plan/phase-2-reliability.md` (§7) listed eight open decisions; the human confirmed them on 2026-12-01.

Constraints:
- Domain does not change.
- Application must not reference EF Core, RabbitMQ or Npgsql.
- Each service owns its database and its own `outbox_messages` / `inbox_messages` tables.
- Delivery remains **at-least-once**; no consumer assumes exactly-once.
- No MassTransit, Wolverine, NServiceBus, Rebus or CAP.
- `docs/messaging.md` §§5–6 are the normative design for the tables and relay.

## Decision

### 1. Write the outbox row before the business commit

`EfCoreIntegrationEventPublisher` (in the new `Ordo.BuildingBlocks.Messaging.EfCore`) implements `IIntegrationEventPublisher`. It serializes the event with the shared `MessagingJson` options, builds the `OutboundMessage`/`IntegrationEventEnvelope`, and **adds an `OutboxMessage` row to the current `DbContext`**. It never talks to the broker.

The two Phase 1 handlers currently publish after `SaveChangesAsync`:
- `src/Orders/Ordo.Orders.Application/CreateOrderHandler.cs`
- `src/Inventory/Ordo.Inventory.Application/OrderCreatedHandler.cs`

Both will call `PublishAsync` **before** `SaveChangesAsync`, so the business change and the outbox row commit in one transaction. This is a deliberate, minimal change in Application and a documented deviation from the roadmap sentence "Application code must not change". The alternative (publisher performs a second `SaveChanges`) reintroduces the dual-write and is rejected.

### 2. Register the publisher per service, not in the RabbitMQ adapter

`AddRabbitMqMessaging` stops registering `IIntegrationEventPublisher`. Each service's composition root registers its explicit implementation:
- Orders and Inventory register `AddOutboxPublisher<OrdersDbContext>()` / `AddOutboxPublisher<InventoryDbContext>()`.
- `DirectIntegrationEventPublisher` remains available only for tests or a deliberate direct-publish configuration; it is not registered implicitly.

This makes the direct-vs-outbox choice visible and prevents ambiguous double registrations.

### 3. Outbox table and relay

`Ordo.BuildingBlocks.Messaging.EfCore` contains `OutboxMessage`, `InboxMessage`, model-builder extensions and the relay. The table shape and partial index follow `docs/messaging.md` §5 exactly (`id`, `type`, `payload`, `headers`, `occurred_on_utc`, `processed_on_utc`, `dead_lettered_on_utc`, `attempts`, `last_error`).

The relay is a `BackgroundService` that, per batch and inside a transaction, selects pending rows with:

```sql
SELECT ... FROM outbox_messages
WHERE processed_on_utc IS NULL AND dead_lettered_on_utc IS NULL
ORDER BY occurred_on_utc
LIMIT @batchSize
FOR UPDATE SKIP LOCKED;
```

`FOR UPDATE SKIP LOCKED` is PostgreSQL syntax documented in the `SELECT` reference (PostgreSQL 16). The relay publishes through `IBrokerPublisher`, waits for the publisher confirm, and only then sets `processed_on_utc`. On failure it increments `attempts`, stores `last_error`, and after `MaxAttempts` sets `dead_lettered_on_utc`. Batch size, poll interval, max attempts and retention age are configuration. A retention service deletes processed rows older than the configured age. The relay does not use an id/timestamp cursor; `processed_on_utc IS NULL` is the source of truth.

Ordering is by `occurred_on_utc`, but strict per-aggregate ordering across multiple relay instances is not guaranteed; consumers must keep tolerating stale events.

### 4. Inbox in the consumer dispatch, keyed by the envelope message id

`Messaging.Abstractions` gains a small port:

```csharp
public interface IInboxStore
{
    Task<IInboxTransaction> BeginAsync(Guid messageId, string consumer, CancellationToken cancellationToken);
}

public interface IInboxTransaction : IAsyncDisposable
{
    bool IsDuplicate { get; }
    Task CommitAsync(CancellationToken cancellationToken);
    Task RollbackAsync(CancellationToken cancellationToken);
}
```

`ConsumerSubscription.Dispatch` receives the `IntegrationEventEnvelope` (not only the body-deserialized event), so the inbox uses the real broker `message_id`. `RabbitMqConsumerHost` passes the envelope. The inbox implementation opens a transaction on the service's scoped `DbContext`, inserts `(message_id, consumer)`, and:
- duplicate → `ack` and skip without running the handler;
- new → run the handler in the same transaction, commit, then `ack`;
- handler throws → rollback and classify as transient/permanent for retry.

The `consumer` name is the queue name (for example `inventory.on-order-created`), so multiple consumers of the same event dedupe independently. If `IInboxStore` is not registered, the dispatch behaves as in Phase 1.

This requires the inbox row, the handler's business change and any outbox rows to share the same `DbContext` transaction. The existing explicit `SaveChangesAsync` in handlers stays; the dispatch owns the surrounding transaction.

### 5. Retry queues and parking-lot DLQ

Use **quorum** queues for the retry tiers and the parking lot. RabbitMQ 4.4 documents that quorum queues support per-queue and per-message TTL and dead-lettering, so the classic-queue fallback is not needed. For each consumer queue `<queue>`:
- declare `<queue>.retry.<n>` (quorum, durable) with an `x-message-ttl` per configured tier and a dead-letter exchange of `""` (default exchange) with routing key `<queue>`;
- declare `<queue>.dlq` (quorum, durable) as the parking lot;
- never dead-letter back to `ordo.events`, which would re-deliver to every subscriber.

Attempt counting uses the application header `x-ordo-attempt`, incremented by the adapter; do not read `x-death`. Classification:
- **Permanent** (deserialization, unknown type, invalid contract, unrecoverable business rule): publish directly to `<queue>.dlq` with the reason.
- **Transient** (database unavailable, concurrency conflict, timeout): publish to `<queue>.retry.<attempt>`; after the last tier, `<queue>.dlq`.

Log message id, type, correlation id, attempt and outcome. A replay tool is out of scope.

### 6. Idempotency-Key on `POST /orders`

`POST /orders` reads the optional `Idempotency-Key` header and passes it to `CreateOrderCommand`. Orders owns an `idempotency_keys` table:

```sql
CREATE TABLE idempotency_keys (
    key             text        PRIMARY KEY,
    order_id        uuid        NOT NULL,
    request_hash    text        NOT NULL,
    created_on_utc  timestamptz NOT NULL
);
```

The handler computes a deterministic request hash (SHA-256 over the normalized request fields, lowercase hex). Behaviour:
- key absent → normal creation;
- key present, not stored → create the order and the key row in the same `SaveChangesAsync`;
- key present with the same hash → return the existing order (no new order);
- key present with a different hash → **409 Conflict**;
- concurrent unique violation → read the existing row and apply the same rules.

No new package is needed; `System.Security.Cryptography` is in the BCL.

### 7. ADR 0007 timing

ADR 0007 remains **Accepted but not implemented** in Phase 2. The inbox gets the real `message_id` from the envelope without changing the handler contract. Passing `MessageContext` to every handler (and removing `EventId`/`OccurredAtUtc` from `IIntegrationEvent`) is deferred until a phase that needs it, likely Phase 5. The known gap (handlers see default `EventId`/`OccurredAtUtc`) stays documented and must not be hidden by tests.

### 8. Correlation, tracing and delivery

- `correlation_id` stays the aggregate id (`PartitionKey`) in Phase 2, as in Phase 1.
- `traceparent` is captured from `Activity.Current?.Id` when writing the outbox row and restored when publishing. Full W3C propagation, `ActivitySource`s and OpenTelemetry are Phase 5.
- One commit per slice, with build/tests/format green. Integration tests require Docker. The phase is large enough for chained PRs; local work follows the same slice boundaries.

## Consequences

- Positive: business state and event publication become atomic; duplicates are dropped by the inbox; transient failures get backoff; permanent failures are inspectable in a parking lot; `POST /orders` becomes retry-safe.
- Positive: the reliability mechanics stay hand-built, which is the learning goal (ADR 0003).
- Negative: Application changes in two handlers, so the roadmap phrase "Application code must not change" is not literally true; this ADR records the deviation.
- Negative: the relay and inbox add raw SQL, transactions and new failure modes. `FOR UPDATE SKIP LOCKED` and the quorum TTL/dead-letter combination need real PostgreSQL/RabbitMQ integration tests.
- Negative: quorum queues with message TTL add per-message memory overhead (RabbitMQ documents 16 bytes per message).
- Revisit: after Phase 2, compare the hand-built implementation with a library in an isolated spike/ADR (roadmap extras). Revisit ADR 0007 when handlers need message context.

## Verification sources

- RabbitMQ 4.4 quorum queues support message TTL and dead-lettering: <https://www.rabbitmq.com/docs/quorum-queues>
- RabbitMQ 4.4 message TTL and dead-letter behaviour: <https://www.rabbitmq.com/docs/ttl>
- PostgreSQL 16 `SELECT ... FOR UPDATE SKIP LOCKED`: <https://www.postgresql.org/docs/16/sql-select.html>
