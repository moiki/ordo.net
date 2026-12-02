# Ordo

Ordo is a checkout and order-orchestration platform for small and medium businesses, built as a learning project in .NET. A customer places an order, the platform reserves stock, and the next milestone adds payment and notifications.

It is an **event-driven architecture** with one service per bounded context, hexagonal boundaries inside each service, **RabbitMQ** as the first broker and one **PostgreSQL** database per service.

## Status

- **Phase 1 — done:** Orders + Inventory happy path over raw RabbitMQ.
- **Phase 2 — in progress:** the outbox is implemented and Orders publishes through it. Remaining slices: Inventory's outbox, the inbox, retry tiers/parking-lot DLQ and `Idempotency-Key` on `POST /orders`.
- **Next:** a closed demo with `FakePaymentGateway` and Mailpit email notifications. See the [MVP path](docs/roadmap.md#mvp-path-recorded-2026-12-02) and the [session handoff](docs/plans/phase-2-mvp-handoff-2026-12-02.md).
- **Not there yet:** auth/tenant isolation, catalog/pricing, real payment provider, Notifications service, deployment, full observability and Kafka.

## What exists today

- **Orders** and **Inventory**, each with Domain, Application, Infrastructure and Api projects, sharing only `Ordo.Contracts`.
- `POST /orders`, `GET /orders/{orderId}` and the development-only `PUT /inventory/stock/{productId}`.
- `OrderCreatedV1`, `StockReservedV1` and `StockRejectedV1` integration events.
- **Outbox** in `Ordo.BuildingBlocks.Messaging.EfCore` with a `FOR UPDATE SKIP LOCKED` relay, publisher confirms, attempts/dead state and retention. Orders writes business state and events in one transaction.
- **RabbitMQ 7.x async adapter** with a durable topic exchange, quorum queues, manual acknowledgements and prefetch.
- Optimistic concurrency on stock via PostgreSQL `xmin`.
- **Architecture tests** enforcing the dependency rules.
- Local infrastructure via Docker Compose: PostgreSQL, RabbitMQ and Mailpit.

### Known limits of the current state

- Inventory still publishes directly after `SaveChangesAsync` until slice 2.3; this is the remaining dual-write.
- No inbox, retry tiers or parking-lot DLQ yet: transient failures are requeued and permanent ones are dropped with a nack.
- `POST /orders` trusts client-supplied prices, and the stock endpoint has no authentication. Both are development-only and their demo scope is still an open decision.
- No tenant model, payments, notifications, deployment or observability yet.

## Requirements

- .NET SDK **10.x** (`net10.0`, ADR 0004); the repository was verified with `10.0.203`.
- Docker Desktop for the local infrastructure and for the Testcontainers-based tests.

## Commands

```bash
dotnet restore Ordo.slnx
dotnet build Ordo.slnx -c Release --no-restore
dotnet test Ordo.slnx -c Release --no-build
dotnet format Ordo.slnx --verify-no-changes

docker compose -f deploy/docker-compose.yml up -d --wait
docker compose -f deploy/docker-compose.yml down -v
```

## Docs

`docs/` is the detailed source of truth; `AGENTS.md` wins on conflict (the precedence rule lives in its preamble).

- `docs/NAVIGATION.md` — map of the solution and why each project exists (start here)
- `docs/roadmap.md` — current phase, MVP path and acceptance criteria
- `docs/architecture.md`
- `docs/messaging.md`
- `docs/conventions.md`
- `docs/adr/`
- `docs/plans/phase-2-mvp-handoff-2026-12-02.md` — where the current work resumes

## Project READMEs

| Project | Layer | README |
|---|---|---|
| Ordo.Contracts | Contracts | [README](src/Contracts/Ordo.Contracts/README.md) |
| Ordo.BuildingBlocks.Messaging.Abstractions | BuildingBlocks | [README](src/BuildingBlocks/Ordo.BuildingBlocks.Messaging.Abstractions/README.md) |
| Ordo.BuildingBlocks.Messaging.EfCore | BuildingBlocks | [README](src/BuildingBlocks/Ordo.BuildingBlocks.Messaging.EfCore/README.md) |
| Ordo.BuildingBlocks.Messaging.RabbitMq | BuildingBlocks | [README](src/BuildingBlocks/Ordo.BuildingBlocks.Messaging.RabbitMq/README.md) |
| Ordo.Orders.Domain | Domain | [README](src/Orders/Ordo.Orders.Domain/README.md) |
| Ordo.Orders.Application | Application | [README](src/Orders/Ordo.Orders.Application/README.md) |
| Ordo.Orders.Infrastructure | Infrastructure | [README](src/Orders/Ordo.Orders.Infrastructure/README.md) |
| Ordo.Orders.Api | Api | [README](src/Orders/Ordo.Orders.Api/README.md) |
| Ordo.Inventory.Domain | Domain | [README](src/Inventory/Ordo.Inventory.Domain/README.md) |
| Ordo.Inventory.Application | Application | [README](src/Inventory/Ordo.Inventory.Application/README.md) |
| Ordo.Inventory.Infrastructure | Infrastructure | [README](src/Inventory/Ordo.Inventory.Infrastructure/README.md) |
| Ordo.Inventory.Api | Api | [README](src/Inventory/Ordo.Inventory.Api/README.md) |
| Ordo.Inventory.Tests | Tests | [README](tests/Ordo.Inventory.Tests/README.md) |
| Ordo.Messaging.Abstractions.Tests | Tests | [README](tests/Ordo.Messaging.Abstractions.Tests/README.md) |
| Ordo.Messaging.EfCore.Tests | Tests | [README](tests/Ordo.Messaging.EfCore.Tests/README.md) |
| Ordo.Messaging.RabbitMq.Tests | Tests | [README](tests/Ordo.Messaging.RabbitMq.Tests/README.md) |
| Ordo.Orders.Tests | Tests | [README](tests/Ordo.Orders.Tests/README.md) |
| Ordo.ArchitectureTests | Tests | [README](tests/Ordo.ArchitectureTests/README.md) |
| Ordo.Orders.IntegrationTests | Tests | [README](tests/Ordo.Orders.IntegrationTests/README.md) |
| Ordo.Inventory.IntegrationTests | Tests | [README](tests/Ordo.Inventory.IntegrationTests/README.md) |

