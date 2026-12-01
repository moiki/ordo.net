# Phase 1 plan: Orders + Inventory happy path (RabbitMQ)

- Status: **Approved** by the human, with the adjustments in section 4. Slice 5b approved 2026-11-27 (absorbs Slice 6).
- Last updated: 2026-11-27
- Purpose: persist the approved plan so any new agent session can read it. This file is a plan and a progress log. It is **not normative**: `AGENTS.md` and `docs/` still rule. The Phase 1 "Done when" criteria live in `docs/roadmap.md`.

## 1. Verified dependencies (as checked by the agent before planning)

Re-verify with `dotnet package search` before changing any of these. Do not type versions from memory.

| Item | Result |
|---|---|
| SDK | `10.0.203` (complies with ADR 0004) |
| `RabbitMQ.Client` | 7.3.0 (latest at the time). License `Apache-2.0 OR MPL-2.0`, targets `net8.0`. Changelog states compatibility with RabbitMQ 4.3+, so it suits broker 4.4.1 |
| `Testcontainers.RabbitMq`, `Testcontainers.PostgreSql` | 4.x line (nuspec of 4.17.0 verified) |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | 10.0.4, with `Microsoft.EntityFrameworkCore` 10.0.15 (`net10.0`, MIT) |
| `docs/conventions.md` §6 | All four packages are in the **allowed** list |
| Local infra | `rabbitmq:4.4.1-management-alpine`, PostgreSQL 16.16 (validated in Phase 0) |

Documented trade-off: the official RabbitMQ guidance recommends the AMQP 1.0 client for new applications. `AGENTS.md` §3 requires `RabbitMQ.Client` 7.x (AMQP 0-9-1, async `IConnection`/`IChannel`). We follow `AGENTS.md`.

## 2. Decisions taken

1. ADR 0004 and 0005 are provided by the human (already Accepted). The Phase 1 ADR is **0006**.
2. One commit per slice (Conventional Commits), only with build, tests and format green. No push, no amend, no rebase.
3. Orders uses **two queues**: `orders.on-stock-reserved` and `orders.on-stock-rejected`.
4. Admin endpoint: `PUT /inventory/stock/{productId}` with `{ "quantity": n }`. Development only, no authentication in this phase (state it in the project README).
5. End-to-end tests use `Microsoft.AspNetCore.Mvc.Testing` / `WebApplicationFactory` for both hosts.

## 3. ADR 0006: event metadata as members of `IIntegrationEvent`

- Accepted, with this condition: metadata members must **not** be serialized in the JSON body (`System.Text.Json` serializes public properties by default). They are excluded with `[JsonIgnore]` on each concrete record, and a test verifies that the body JSON contains none of those keys.
- `EventType` is the wire type (for example `orders.order-created.v1`) and also the routing key. `PartitionKey` is the aggregate id, carried as a header (it does not affect RabbitMQ routing and is kept for Kafka).
- Rejected alternative: attribute plus reflection registry (registration risk, more fragile tests).

## 4. Adjustments to the original plan

- Slice 0: `AGENTS.md` §5 and `docs/architecture.md` §4 may be edited **only** to reflect that `Messaging.RabbitMq` now exists.
- Slice 2: a permanent failure (deserialization error, unknown type, invalid contract) is **not** requeued: `nack` with `requeue=false`, log an error, leave `TODO(phase-2)` (no DLQ yet). Requeue only transient errors (for example a concurrency conflict). This avoids infinite loops with poison messages. A test covers both cases.
- Slice 5: verify the `xmin` mapping against the current Npgsql documentation before configuring it. Do not invent it.
- Handlers must be naturally idempotent (there is no Inbox until Phase 2). Document each limitation in the project README or in the report.
- Working rhythm:
  - After each slice, a report of at most 5 lines (what changed, commands and real results, pending items), then continue unless a blocking question exists.
  - **Stop and wait for human review** after slice 2 (RabbitMQ adapter) and after slice 5 (Inventory).
  - At the end of slice 7, deliver the final report. **Do not tick the roadmap checkbox.**
- Every new project is created with its `README.md` (`docs/conventions.md` §11).
- If anything contradicts `AGENTS.md` or `docs/`, report the conflict before continuing.

## 5. Slices

| # | Slice | Main content | Tests of the slice |
|---|---|---|---|
| 0 | Docs / ADR | ADR 0006 drafted and accepted; update `architecture.md` §4 and `AGENTS.md` §5 when the RabbitMq project is created | `dotnet format --verify-no-changes`; architecture tests still green |
| 1 | Contracts + abstractions | New members on `IIntegrationEvent`; `OrderCreatedV1`, `StockReservedV1`, `StockRejectedV1` in `Ordo.Contracts/{Orders,Inventory}`; envelope (`Guid.CreateVersion7`, `type`, `occurred_on_utc`, `correlation_id`, `causation_id`, `traceparent`, `partition_key`) and one shared `JsonSerializerOptions` in `Messaging.Abstractions` (camelCase, enums as strings, ignore unknown properties) | Unit: JSON round-trip, wire type, partition key, enums, unknown properties; metadata absent from body; architecture tests extended (every event implements the interface and has a `Vn` suffix). New `tests/Ordo.Messaging.Abstractions.Tests` with README |
| 2 | RabbitMQ adapter | `Ordo.BuildingBlocks.Messaging.RabbitMq`: `RabbitMqBrokerPublisher : IBrokerPublisher` (persistent, `mandatory`, publisher confirms), consumer host as `BackgroundService`, topic exchange `ordo.events`, quorum queues `inventory.on-order-created`, `orders.on-stock-reserved`, `orders.on-stock-rejected`, manual ack, configurable prefetch, basic nack (no retries or DLQ in this phase) | Integration (Testcontainers `rabbitmq:4.4.1-management-alpine`): confirm, persistence, routing key = wire type, envelope headers, ack prevents redelivery, nack redelivers. No `Task.Delay` as synchronization: poll with a timeout |
| 3 | Orders domain + application | `Order` with `Pending → AwaitingPayment / Confirmed / Cancelled`; `CreateOrderCommand` and handler, `GetOrderByIdQuery` and handler, handlers for `StockReservedV1` / `StockRejectedV1`; `Result`, `TimeProvider`, explicit `SaveChangesAsync`, publish **after** commit with a comment on the dual-write | Unit: state machine and invalid transitions; handlers with NSubstitute verifying commit → publish order and tolerance to stale or duplicate events |
| 4 | Orders infrastructure + API | `OrdersDbContext`, EF configuration, migration, repository and unit of work, `AddOrdersInfrastructure`, `POST /orders` (201, `Pending`), `GET /orders/{id}`, `ProblemDetails`, consumers as hosted services | Integration (Testcontainers PostgreSQL): POST persists, GET returns, migration applies |
| 5 | Inventory | `StockItem` with `xmin` as concurrency token, `Reservation`, `PUT /inventory/stock/{productId}`, handler for `OrderCreatedV1` that reserves or publishes `StockRejectedV1` with `unavailableProductIds`, migration, DI | Unit: reservation rules. Integration: set stock → `StockReserved`; insufficient stock → `StockRejected`; **two simultaneous orders for the last unit → exactly one reservation** (a concurrency conflict means retry) |
| 6 | End-to-end | Test code orchestrating both hosts with two PostgreSQL databases and one RabbitMQ | Create stock → create order → poll until `AwaitingPayment`; exceed stock → poll until `Cancelled` |
| 7 | Close-out | READMEs for new projects, report on the dual-write and Phase 1 limits, final commands | `dotnet restore/build/test/format`; **do not tick the roadmap checkbox** |

Dependency order: `0 → 1 → 2 → 3 → 4 → 5 → 6 → 7`.

## 6. Known risks

1. **Intentional dual-write:** a crash between commit and publish loses the event. Documented in code and report. Fixed in Phase 2, not patched now.
2. **No Inbox in Phase 1:** handlers must be naturally idempotent (look up the reservation by `orderId`, ignore obsolete transitions). Real duplicates can still produce duplicate events; report it as a known limitation.
3. **`xmin`:** verify the `uint` to `xmin` mapping with the current Npgsql documentation before writing the configuration.
4. **Publisher confirms and `mandatory` returns:** the returned-message callback must be handled; slice 2 integration tests cover it.
5. **Ordering:** quorum queues do not guarantee strict ordering with several consumers. The partition key is carried but not used for ordering in RabbitMQ. Handlers tolerate stale events.
6. **CI with Testcontainers:** if the runner has no Docker, report it clearly instead of skipping tests.
7. **Test isolation:** unique DB names/queue or exchange names per test collection to avoid interference between hosts.
8. **Integration flakiness:** async E2E tests must use polling with timeout (no `Thread.Sleep`); both hosts started before triggering the flow; avoid shared static mutable state.
9. **Handler metadata gap:** handlers currently see default `EventId/OccurredAtUtc` from body-deserialized `[JsonIgnore]` members. 5b integration tests must assert observable behavior (HTTP/DB/reservations), not this internal gap. ADR 0007 is Accepted (2026-12-01) but not implemented.

## 7. Progress log

Commit mapping inferred from `git log` (the agent had no copy of this plan when asked). Update this table at each review.

| Slice | Commit | Status |
|---|---|---|
| 0 | `12fbf40` | Done |
| 1 | `d801757` | Done |
| 2 | `f3c9181` | Done (review gate reached) |
| 3 | `c953243` | Done |
| 4 | `166120d` | Done, **without** PostgreSQL integration tests |
| 5 | `111441a` | Done, **without** PostgreSQL integration tests and without the real-database concurrency test |
| 5b | `38d3785`..`bb5a191` (6 commits) | Done 2026-12-01. Absorbed Slice 6: integration projects cover the missing slice 4/5 PostgreSQL integration and the Phase 1 E2E/concurrency "Done when" criteria. Also includes the RabbitMQ test static-state fix and ADR 0007 draft (Proposed, no implementation). |
| 6 | absorbed by 5b | E2E scope moved into 5b to avoid duplicated setup. |
| 7 | docs commits of 2026-12-01 | Done: READMEs normalized, documentation drift fixed, `docs/reports/phase-1-final-2026-12-01.md` written, full validation green (77/77). Roadmap **not** ticked; ADR statuses unchanged. Awaiting human gate. |

Open items found in the slice 5 review:

- `EventId` and `OccurredAtUtc` are read from AMQP headers into the envelope, but the handler receives the body-deserialized event, where those `[JsonIgnore]` members are empty. ADR 0007 draft created as Proposed (`docs/adr/0007-message-context-for-integration-handlers.md`); accepted 2026-12-01, still no implementation.
- Mutable static state in `RecordingHandler` and `TransientHandler` (`tests/Ordo.Messaging.RabbitMq.Tests/RabbitMqAdapterTests.cs`) — fixed in 5b.
- ADR 0001 to 0003 accepted 2026-12-01.
- `docs/NAVIGATION.md` drift (non-normative guide) — snapshot/banner/clarifications updated in docs changes; still non-normative.
