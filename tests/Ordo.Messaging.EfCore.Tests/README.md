# Ordo.Messaging.EfCore.Tests
**Purpose:** Tests for the hand-built outbox building block.
**Layer:** Tests.
**May reference:** `Ordo.BuildingBlocks.Messaging.EfCore`, `Ordo.BuildingBlocks.Messaging.Abstractions`, `Ordo.Contracts`, EF Core, Npgsql and Testcontainers, per [docs/architecture.md](../../../docs/architecture.md) §4.
**Contains:** `EfCoreIntegrationEventPublisherTests` (the publisher adds an unsaved pending row, persists it through `SaveChangesAsync`, and writes the envelope headers) and the PostgreSQL/`TestOutboxDbContext` fixtures.
**Does NOT contain:** Tests for the relay, inbox, retry/DLQ or idempotency; those slices add them.
**How to test:** `dotnet test Ordo.slnx -c Release --no-build`. Requires Docker for the PostgreSQL 16 Testcontainer.
**Status:** Slice 2.1.
