# Ordo.Orders.IntegrationTests

Integration tests for the Orders HTTP + persistence flow and the Phase 1 Orders/Inventory happy path over real infrastructure.

**Contains:** Testcontainers PostgreSQL/RabbitMQ, `WebApplicationFactory`-based API tests, eventual-consistency polling helpers.

**Does NOT contain:** unit tests (see `tests/Ordo.Orders.Tests`) or production code.

**Dependencies:** `Ordo.Orders.Api`, `Ordo.Inventory.Api` (for E2E flow), Testcontainers, xUnit, Shouldly, `Microsoft.AspNetCore.Mvc.Testing`.
