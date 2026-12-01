# Ordo.BuildingBlocks.Messaging.EfCore
**Purpose:** EF Core implementation of the hand-built transactional outbox (Phase 2).
**Layer:** BuildingBlocks (technical infrastructure only).
**May reference:** `Ordo.BuildingBlocks.Messaging.Abstractions` and `Microsoft.EntityFrameworkCore`, per [docs/architecture.md](../../../docs/architecture.md) §4.
**Contains:** `OutboxMessage` (one pending integration event), `IOutboxDbContext` (the service `DbContext` surface), `EfCoreIntegrationEventPublisher` (adds a row to the current `DbContext`; never talks to the broker), `OutboxMessageConfiguration` and `ApplyOutboxMessaging`.
**Does NOT contain:** Business logic, the relay, inbox, retry queues, DLQ or retention. Those arrive in later Phase 2 slices.
**How to test:** `dotnet test Ordo.slnx -c Release --no-build`; `Ordo.Messaging.EfCore.Tests` uses Testcontainers with PostgreSQL 16.
**Status:** Slice 2.1: outbox mapping and publisher. Relay, inbox, retry/DLQ and idempotency are `TODO(phase-2)`.
