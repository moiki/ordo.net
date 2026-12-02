# Ordo.BuildingBlocks.Messaging.EfCore
**Purpose:** EF Core implementation of the hand-built transactional outbox (Phase 2).
**Layer:** BuildingBlocks (technical infrastructure only).
**May reference:** `Ordo.BuildingBlocks.Messaging.Abstractions`, `Microsoft.EntityFrameworkCore` and `Microsoft.Extensions.*` (Options, DependencyInjection.Abstractions, Hosting.Abstractions, Logging.Abstractions), per [docs/architecture.md](../../../docs/architecture.md) §4.
**Contains:** `OutboxMessage` (one pending integration event), `IOutboxDbContext` (the service `DbContext` surface), `EfCoreIntegrationEventPublisher` (adds a row to the current `DbContext`; never talks to the broker), `OutboxMessageConfiguration` and `ApplyOutboxMessaging`. Slice 2.2 adds the relay: `OutboxOptions`, `OutboxMessageFactory.ToEnvelope`, `OutboxBatchProcessor` (locks a batch with `FOR UPDATE SKIP LOCKED`, publishes with confirms, records attempts/errors and dead-letters after `MaxAttempts`), `OutboxRelay`, `OutboxRetentionProcessor`/`OutboxRetentionService`, and `AddOutboxPublisher<TContext>()`/`AddOutboxRelay()`.
**Does NOT contain:** Business logic, the inbox, broker-side retry queues/DLQ or idempotency. Those arrive in later Phase 2 slices.
**How to test:** `dotnet test Ordo.slnx -c Release --no-build`; `Ordo.Messaging.EfCore.Tests` uses Testcontainers with PostgreSQL 16 and RabbitMQ 4.4.1.
**Status:** Slice 2.2: outbox mapping, publisher, relay and retention. Inbox, retry/DLQ and idempotency are `TODO(phase-2)`.
