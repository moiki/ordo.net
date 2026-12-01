# Ordo.Inventory.IntegrationTests

**Purpose:** verify Inventory reservation concurrency against real PostgreSQL (`xmin` optimistic concurrency).

**Layer:** Tests.

**May reference:** `Ordo.Inventory.Api`, `Ordo.Inventory.Infrastructure`, `Ordo.Orders.Infrastructure` (see `docs/architecture.md`).

**Contains:** `InventoryConcurrencyIntegrationTests` and Testcontainers PostgreSQL/RabbitMQ fixtures. It seeds stock through the admin endpoint, then races two `DbContext` reservations with a barrier.

**Does NOT contain:** unit tests (see `tests/Ordo.Inventory.Tests`) or production code.

**How to test:** `dotnet test tests/Ordo.Inventory.IntegrationTests -c Release --verbosity minimal` (requires Docker).

**Status:** 1 test proving exactly one of two simultaneous reservations for the last unit succeeds. It exercises the DB/`xmin` layer, not two concurrent HTTP orders end to end.
