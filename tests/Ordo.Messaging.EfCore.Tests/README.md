# Ordo.Messaging.EfCore.Tests
**Purpose:** Tests for the hand-built outbox building block.
**Layer:** Tests.
**May reference:** `Ordo.BuildingBlocks.Messaging.EfCore`, `Ordo.BuildingBlocks.Messaging.Abstractions`, `Ordo.Contracts`, EF Core, Npgsql and Testcontainers, per [docs/architecture.md](../../../docs/architecture.md) §4.
**Contains:** `EfCoreIntegrationEventPublisherTests` (the publisher adds an unsaved pending row, persists it through `SaveChangesAsync`, and writes the envelope headers); `OutboxRelayTests` (publish + mark processed, broker failure then recovery, dead-letter after `MaxAttempts`, two processors with `SKIP LOCKED`, retention); `OutboxRelayRabbitMqTests` (end-to-end through `RabbitMqBrokerPublisher`, broker application stopped and restarted on the same endpoint); and the PostgreSQL, RabbitMQ and `TestOutboxDbContext` fixtures.
**Does NOT contain:** Tests for the inbox, broker-side retry/DLQ or idempotency; those slices add them.
**How to test:** `dotnet test Ordo.slnx -c Release --no-build`. Requires Docker for the PostgreSQL 16 and RabbitMQ 4.4.1 Testcontainers.
**Status:** Slice 2.2.
