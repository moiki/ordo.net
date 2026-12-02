# Ordo.Orders.Application
**Purpose:** Hosts Orders use cases and the ports they depend on.
**Layer:** Application.
**May reference:** `Ordo.Orders.Domain`, `Ordo.Contracts`, `Ordo.BuildingBlocks.Messaging.Abstractions`.
**Contains:** `CreateOrderHandler`, `GetOrderHandler`, `StockReservedHandler`, `StockRejectedHandler`, command/query DTOs, `IOrderRepository`, `IUnitOfWork`, `Result<T>`/`Error` and the explicit domain-to-integration event mapper.
**Does NOT contain:** EF Core, RabbitMQ, ASP.NET or mediator libraries (see [AGENTS.md](../../../AGENTS.md) §6 and §3).
**How to test:** `dotnet test Ordo.slnx -c Release --no-build` from the repo root, including `tests/Ordo.Orders.Tests`.
**Status:** Phase 1 use cases implemented. Since slice 2.2, `CreateOrderHandler` calls `PublishAsync` before `SaveChangesAsync`: the outbox publisher only adds a row to the current `DbContext`, so the order and the outbox row commit together (ADR 0008). No other TODO(phase-N) here.
