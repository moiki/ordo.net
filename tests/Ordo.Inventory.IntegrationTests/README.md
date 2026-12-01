# Ordo.Inventory.IntegrationTests

Integration tests for Inventory concurrency behavior using real PostgreSQL (`xmin` optimistic concurrency).

**Contains:** Testcontainers PostgreSQL/RabbitMQ fixtures and concurrency integration tests.

**Does NOT contain:** unit tests (see `tests/Ordo.Inventory.Tests`) or production code.

**Dependencies:** `Ordo.Inventory.Api`, `Ordo.Orders.Api` (test host wiring where needed), Testcontainers, xUnit, Shouldly, `Microsoft.AspNetCore.Mvc.Testing`.
