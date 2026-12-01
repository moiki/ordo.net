# Ordo.Orders.IntegrationTests

**Purpose:** verify the Orders HTTP + persistence flow and the Phase 1 Orders/Inventory happy path against real infrastructure.

**Layer:** Tests.

**May reference:** `Ordo.Orders.Api`, `Ordo.Orders.Infrastructure`, `Ordo.Inventory.Api`, `Ordo.Inventory.Infrastructure` (see `docs/architecture.md`).

**Contains:** `OrdersApiIntegrationTests` (POST persists, GET returns) and `Phase1EndToEndTests` (`AwaitingPayment` happy path, `Cancelled` on insufficient stock), plus Testcontainers PostgreSQL/RabbitMQ fixtures and polling helpers. No sleeps: it polls with a timeout.

**Does NOT contain:** unit tests (see `tests/Ordo.Orders.Tests`) or production code.

**How to test:** `dotnet test tests/Ordo.Orders.IntegrationTests -c Release --verbosity minimal` (requires Docker).

**Status:** 3 tests covering the Phase 1 "Done when" end-to-end criteria. Event metadata read from `[JsonIgnore]` members is still a known gap (ADR 0007, Accepted but not yet implemented), so assertions target HTTP/DB state.
