# Phase 2 → MVP handoff (2026-12-02)

- **Status:** active handoff. Slice 2.3 is planned but **not started**.
- **Purpose:** let a fresh session resume tomorrow without re-deriving context. This file is a plan and a progress log; it is **not normative**. `AGENTS.md`, `docs/roadmap.md`, `docs/messaging.md` and `docs/architecture.md` rule.
- **Branch:** `main`, last commit `f2fd615`, nothing pushed.
- **Last verified code state:** slice 2.2 — restore OK, build `0 warnings / 0 errors`, `85/85` tests, `dotnet format --verify-no-changes` clean. The two commits after it (`2a68ce6`, `f2fd615`) are docs/chore only.

## 1. Read first, in this order

1. `AGENTS.md` — non-negotiable rules.
2. `docs/roadmap.md` — current phase, the recorded MVP path and the Phase 2 execution plan.
3. `docs/messaging.md` §§4–6 — topology, outbox, inbox.
4. `docs/adr/0008-phase-2-reliability-design.md` — accepted design and deviations.
5. This file.
6. Optional detail: `/Users/moisesreyes/.opencode/plan/phase-2-reliability.md` (the full working plan, outside the repo).

## 2. Where the code is

Implemented and committed:

| Commit | Slice | Content |
|---|---|---|
| `6ffd398` | 2.0 | ADR 0008 drafted |
| `912755e` | 2.0 | ADR 0008 accepted |
| `6caa8dc` | 2.1 | `Messaging.EfCore`: outbox types, mapping, `EfCoreIntegrationEventPublisher` |
| `557d2ce` | 2.2 | Orders: publish-before-save, `IOutboxDbContext`, relay, retention, migration |
| `2a68ce6` | docs | Roadmap/messaging correction note for the publish-before-save deviation |
| `f2fd615` | chore | `.openidea/` ignored |

Current behavior:

- **Orders** publishes through the outbox. `CreateOrderHandler` publishes before `SaveChangesAsync`; the relay polls `outbox_messages` with `FOR UPDATE SKIP LOCKED` and the retention job deletes old processed rows.
- **Inventory** still publishes **directly** after `SaveChangesAsync` (`TODO(phase-2)` in `src/Inventory/Ordo.Inventory.Api/Program.cs`). This is the only remaining dual-write.
- No inbox, no retry tiers, no parking-lot DLQ, no `Idempotency-Key` yet.
- 20 projects. Payments and Notifications do not exist.

## 3. Decisions recorded on 2026-12-02

| Decision | Status |
|---|---|
| Phase 2 order: 2.3 → 2.4 → 2.5 → 2.6 → 2.7, one commit per slice, build/tests/format green | Recorded |
| Publish-before-save in both handlers is the accepted outbox deviation | Accepted (ADR 0008) |
| 2.5: verify quorum `x-message-ttl` support on RabbitMQ 4.4.1 first; if unsupported, classic durable queues **only for retry tiers** + ADR | Recorded criterion |
| Closed demo = Phase 3 with `FakePaymentGateway` + email part of Phase 4, slices D1–D4 | Recorded |
| Kafka stays out of the MVP; RabbitMQ is the only broker | Recorded |
| `MailKit` for the SMTP adapter | **Pending approval** (ask before D3) |
| Server-side price list instead of trusting client prices | **Pending decision** (recommended before the demo) |
| Static API key for the closed demo instead of full auth/tenant | **Pending decision** |
| Demo deployment target | **Pending decision** (needed at D4) |

Do not start D3 or the commercial-scope work until the four pending items are answered. Phase 2 does not depend on them.

## 4. Next: slice 2.3 — Inventory outbox

Goal: Inventory commits the reservation/rejection and the outbox row in the same transaction, and stops using `DirectIntegrationEventPublisher`.

### 4.1 Checklist

1. Add the project reference:
   ```bash
   dotnet add src/Inventory/Ordo.Inventory.Infrastructure/Ordo.Inventory.Infrastructure.csproj \
     reference src/BuildingBlocks/Ordo.BuildingBlocks.Messaging.EfCore/Ordo.BuildingBlocks.Messaging.EfCore.csproj
   ```
2. `InventoryDbContext` implements `IOutboxDbContext`, exposes `DbSet<OutboxMessage>` and calls `ApplyOutboxMessaging()` after `ApplyConfigurationsFromAssembly(...)`.
3. `src/Inventory/Ordo.Inventory.Application/OrderCreatedHandler.cs`: move `publisher.PublishAsync(...)` **before** `unitOfWork.SaveChangesAsync(...)`, mirroring `CreateOrderHandler`. Keep `reservation.ClearDomainEvents()` after the successful save.
   - The `ChangeTracker.Clear()` already performed by `EfCoreUnitOfWork` on `ConcurrencyConflict` discards the outbox row from the failed attempt, so the retry loop stays atomic per attempt.
   - A fake publisher cannot show that rollback. Prove atomicity with EF/PostgreSQL, not with the in-memory fake.
4. `src/Inventory/Ordo.Inventory.Api/Program.cs`: delete the explicit `DirectIntegrationEventPublisher` registration and its TODO; add:
   ```csharp
   builder.Services.AddOutboxPublisher<InventoryDbContext>();
   builder.Services.AddOutboxRelay(options =>
       builder.Configuration.GetSection(OutboxOptions.SectionName).Bind(options));
   ```
   Keep `AddRabbitMqMessaging` (the relay needs `IBrokerPublisher`).
5. Add the same `Outbox` section that Orders has to `src/Inventory/Ordo.Inventory.Api/appsettings.json`.
6. Create the migration:
   ```bash
   dotnet ef migrations add AddOutboxMessages \
     --project src/Inventory/Ordo.Inventory.Infrastructure \
     --startup-project src/Inventory/Ordo.Inventory.Api
   ```
   Convert the generated files to **file-scoped namespaces** and strip the BOM, otherwise `dotnet format` fails with `IDE0161`/`CHARSET`. Check the snapshot too.
7. Tests:
   - `tests/Ordo.Inventory.Tests`: add call-order tracking to `TestDoubles.EventPublisher`/`UnitOfWork` (same pattern as `tests/Ordo.Orders.Tests`) and assert `["publish", "save"]` on the success path. Keep the existing rejection, duplicate and conflict tests green.
   - `tests/Ordo.Inventory.IntegrationTests`: existing concurrency test must stay green with the new migration.
   - `tests/Ordo.Orders.IntegrationTests`: Phase 1 E2E (happy path and over-stock) must stay green. This is the regression that proves Inventory still publishes after switching to the outbox.
8. READMEs in the same commit: `Ordo.Inventory.Infrastructure` (new reference, outbox, migration) and `Ordo.Inventory.Api` (outbox registration). Update `Ordo.Inventory.Application` only where its status text is now wrong.
9. Full gate:
   ```bash
   dotnet restore Ordo.slnx
   dotnet build Ordo.slnx -c Release --no-restore
   dotnet test Ordo.slnx -c Release --no-build
   dotnet format Ordo.slnx --verify-no-changes
   ```
   Docker must be running for Testcontainers.
10. Commit (example): `feat(inventory): move inventory messaging to the outbox`.

### 4.2 Report at the end of the slice

State what changed, the real command results, deviations from the docs, `TODO(phase-2)` items, and open questions. Keep it short.

## 5. Remaining Phase 2 slices

### 2.4 — Inbox

- Add `InboxMessage`, `IInboxDbContext` and `IInboxStore`/`IInboxTransaction`; the store interface goes in `Messaging.Abstractions` (no EF there), the implementation in `Messaging.EfCore`.
- `BeginAsync` opens a transaction on the service `DbContext`, inserts `(message_id, consumer, processed_on_utc)` with `ON CONFLICT DO NOTHING`, and reports whether it was a duplicate. The handler's `SaveChangesAsync` joins that transaction; commit, then ack. Duplicate → rollback + ack + skip. Exception → rollback + nack.
- `ConsumerSubscription` must pass the `IntegrationEventEnvelope`, not only the deserialized event: `EventId` is `[JsonIgnore]`, so the envelope `message_id` is the only correct source. Consumer name = queue name.
- The host resolves the store per message scope optionally, so a service without inbox keeps Phase 1 behavior.
- Migrations in **both** Orders and Inventory; `AddInboxStore<TContext>()` DI helper; READMEs.
- Test: deliver the same envelope twice → one business effect, second ack + skip.
- Handlers must not open their own transaction.

### 2.5 — Retry tiers + DLQ

- Verify first in the RabbitMQ 4.4.1 docs that quorum queues accept `x-message-ttl`. Do not guess. If they do not, use classic durable queues only for retry tiers and write the ADR.
- Per `<queue>`: `<queue>.retry.<n>` with its TTL, `x-dead-letter-exchange: ""` and `x-dead-letter-routing-key: <queue>`; plus `<queue>.dlq` (parking lot, no TTL).
- Never dead-letter to `ordo.events`; it would fan out to every subscriber.
- Transient failure: publish a copy to the retry tier with `x-ordo-attempt` incremented, then ack; after the last tier, publish to `.dlq` with the reason. Permanent failure: straight to `.dlq` with the reason. If publishing the retry copy fails, nack and requeue rather than lose the message.
- The host needs a dedicated publish channel for retries; channels are not thread-safe.
- Log message id, wire type, correlation id, attempt and outcome. Do not log payloads with personal data.
- Tests with a deliberately failing handler in a test host: transient retries then succeeds; permanent reaches `.dlq` with the reason; exhausted tiers reach `.dlq`. Consume the DLQ through a plain RabbitMQ channel to assert headers/body.
- Avoid `Task.Delay` as synchronization; poll with a timeout.

### 2.6 — `Idempotency-Key` on `POST /orders`

- Read the optional `Idempotency-Key` header in the endpoint (`[FromHeader(Name = "Idempotency-Key")] string? key`), pass it on the command.
- `idempotency_keys`: `key` PK, `order_id`, `request_hash`, `created_on_utc`. Migration in Orders.
- Hash a canonical representation of customer + currency + lines (including the client-supplied unit price) with SHA-256 in Application.
- The idempotency row and the order go in the **same** `SaveChanges`. Extend Orders' `IUnitOfWork` to return a `SaveOutcome` with `DuplicateKey`; translate PostgreSQL `23505` on the idempotency PK in Infrastructure, never in Application.
- Same key + same hash → return the existing order (201 with its `Location`). Same key + different hash → `order.idempotency-conflict` → 409. No key → current behavior.
- Clear the change tracker before re-reading after a duplicate-key failure so the rolled-back outbox row/order do not leak into the response path.
- Tests: same key twice → one order; different payload → 409; concurrent same key → one order; no key → unchanged.
- `Idempotency-Key` is global for now; there is no tenant. Document that.

### 2.7 — Checkpoint, docs and close-out

- ADR 0004 checkpoint: use `dotnet package search` for current versions, then inspect the `.nuspec` target-framework groups for `net11.0` support of Npgsql EF, `RabbitMQ.Client`, OpenTelemetry and Testcontainers. Do **not** migrate. The human decides; a new ADR records it.
- Fix known doc drift: root `README.md` still says “Phase 0 foundations”; `docs/NAVIGATION.md` says “No existe Inbox ni Outbox”; project READMEs.
- Write `docs/reports/phase-2-final-<date>.md` with the real command results.
- Do **not** tick the Phase 2 checkbox in `docs/roadmap.md`; only the human confirms.

## 6. Closed demo after Phase 2 (slices D1–D4)

Scope: Phase 3 with the fake gateway plus the email part of Phase 4. Local-only unless a deployment is approved.

- **D1 Payments:** 4 projects + READMEs; `Payment` aggregate, `IPaymentGateway`, `FakePaymentGateway` (success/decline/timeout), consume `StockReserved`, idempotent per `OrderId`, publish `PaymentCompletedV1`/`PaymentFailedV1` through the outbox.
- **D2 Saga:** Orders consume payment events → `OrderConfirmedV1`/`OrderCancelledV1`; Inventory consumes those → commit reservation / release stock (compensation). Outbox + inbox everywhere. E2E happy path and decline path.
- **D3 Notifications:** 4 projects + READMEs; consume `OrderConfirmed`/`OrderCancelled`, `IEmailSender` → SMTP Mailpit `localhost:1025`, `NotificationLog` dedupe, one email per transition. Requires the `MailKit` approval (or a BCL-only fallback if the human prefers).
- **D4 Runbook:** compose up, seed stock, create order with `Idempotency-Key`, show the email in Mailpit `:8025`, run the decline scenario and show released stock. Decide the deployment target here.

Adding services also means: new project READMEs, root README table, and extending `tests/Ordo.ArchitectureTests` so Payments and Notifications get the same Application allowlist and cross-service boundary checks (the current matrix only recognizes Orders and Inventory). Never weaken an existing rule.

## 7. Commercial scope decisions (after the demo)

| Decision | Recommendation | Why it matters |
|---|---|---|
| Catalog/pricing | Minimal server-side price list in Orders first; a Catalog service later | `POST /orders` currently trusts client prices |
| Auth/tenant | Static API key + fixed tenant for the closed demo; multi-tenant JWT with an ADR later | Stock endpoint and order creation are unauthenticated today |
| Real payment | Stripe sandbox behind `IPaymentGateway` after the demo; approval + ADR (SDK not allowed yet) | Fake gateway is not a commercial payment path |
| Deployment | Decide at D4; no CI deploy steps until planned | A demo testers cannot reach is not a demo |

## 8. Guardrails

- `AGENTS.md` wins over every doc. Propose a plan and wait for approval before non-trivial slices.
- No push, amend or rebase unless explicitly instructed. One commit per slice, Conventional Commits.
- No new packages without approval; no MediatR, MassTransit, Wolverine, NServiceBus, Rebus or CAP.
- Domain references nothing; Application never references EF Core, RabbitMQ or Npgsql; services never reference each other.
- Use `TimeProvider`; no `DateTime.UtcNow`, `async void`, `.Result`, `.Wait()`, `Thread.Sleep`, swallowed exceptions.
- Never edit ADR 0008's accepted content or the Phase 1 snapshots (`docs/plans/phase-1.md`, `docs/reports/phase-1-*`). Supersede with a new ADR if needed.
- Keep the roadmap/messaging correction note about publish-before-save.

## 9. Environment and gotchas

- SDK `10.0.203`; `net10.0`; `dotnet ef` 10.0.15. Confirm with `dotnet --version` before starting.
- Docker Desktop must be running for Testcontainers. `docker compose -f deploy/docker-compose.yml up -d --wait` brings up Postgres 16.16, RabbitMQ 4.4.1 and Mailpit (SMTP 1025, UI/API 8025).
- Testcontainers restart assigns a new host port. For broker-outage tests use `rabbitmqctl stop_app` / `start_app` **inside** the container so the endpoint stays stable and the lazy reconnection is exercised.
- Existing service queues are quorum. Changing queue arguments on redeclare fails; new retry/DLQ names are safe, but a dev reset may need `docker compose ... down -v`.
- `dotnet test Ordo.slnx` requires Docker even when the unit tests themselves do not.
- `dotnet ef migrations add` emits a BOM and a block-scoped namespace; normalize both before `dotnet format`.

## 10. First actions tomorrow

1. `git -C /Users/moisesreyes/develop/ordoPlatform log --oneline -5` and `git status --short` — expect `f2fd615` or the docs commit that records this handoff, clean tree.
2. `dotnet --version`; `docker info` — expect 10.0.203 and a running daemon.
3. Read the files in section 1.
4. Confirm with the human that the recorded Phase 2 plan is approved, then implement 2.3 following section 4.
5. Run the full gate and report real results; commit only if everything is green. Do not push.
