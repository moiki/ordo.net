# Reporte final — Fase 1: Orders + Inventory happy path (RabbitMQ)

- **Fecha**: 2026-12-01
- **Repo**: `/Users/moisesreyes/develop/ordoPlatform`
- **Rama**: `main`
- **Base**: `6c82586` (`docs: add solution navigation guide`)
- **Estado del roadmap**: **Fase 1 NO marcada.** El checkbox solo lo marca el humano (`docs/roadmap.md`, working agreement).
- **Alcance de este cierre**: slice 5b commiteado + slice 7 (drift documental, READMEs, reporte final y validación completa). Sin Outbox, Inbox, retries por tiers ni DLQ: eso es Fase 2.

> Este reporte es una instantánea de trabajo. No es normativo: `AGENTS.md` y `docs/` mandan.

## 1. Resumen ejecutivo

Fase 1 está implementada y validada con infraestructura real: crear stock → crear orden lleva la orden a `AwaitingPayment`; exceder el stock la lleva a `Cancelled`; dos órdenes compitiendo por la última unidad producen exactamente una reserva. La validación completa (PostgreSQL 16.16 + RabbitMQ 4.4.1 reales vía Testcontainers) da **77/77 tests, 0 warnings, format limpio**.

Quedan abiertas únicamente decisiones humanas: aceptar o rechazar las ADR 0001–0003 y 0007, y marcar o no la Fase 1 en el roadmap. Ninguna de las dos cosas la hizo el agente.

## 2. Qué se hizo en este cierre

### 2.1 Commits del slice 5b (ya existían como working tree staged)

| Commit | Contenido |
|---|---|
| `38d3785` | `docs: update navigation snapshot and agents test layout` |
| `dffa74a` | `docs(adr): propose message context for integration event handlers` |
| `a1be347` | `docs(plan): update phase 1 plan for slice 5b absorbing slice 6` |
| `ce73123` | `docs(report): add phase 1 slice 5b progress report` |
| `786e3f5` | `test(messaging): make rabbitmq test handlers instance-scoped` |
| `bb5a191` | `test(integration): add phase 1 orders and inventory integration coverage` |

Sin push, sin amend, sin rebase.

### 2.2 Slice 7 (drift documental)

- `docs/NAVIGATION.md`: 16 → 18 proyectos; añadidos `Orders.IntegrationTests` e `Inventory.IntegrationTests` al árbol y a la tabla; ADR 0007 añadida al resumen; corregido el estado real (los E2E ya existen); eliminadas inconsistencias ya resueltas; banner fechado al cierre.
- `AGENTS.md` §5: añadidos los dos proyectos de integración bajo `tests/`.
- `README.md`: añadidos `Ordo.BuildingBlocks.Messaging.RabbitMq` (faltaba) y los dos proyectos de integración a la tabla; corregida la referencia a `AGENTS.md` §0.
- `docs/conventions.md` §2: eliminada la excepción de `async void`, que contradecía `AGENTS.md` §8 (el conflicto estaba reportado en `NAVIGATION.md`).
- `docs/messaging.md` §2: el ADR mencionado ahora se identifica como ADR 0006 (Accepted).
- READMEs de los dos proyectos de integración: normalizados al template de `docs/conventions.md` §11.
- `docs/roadmap.md`: **no tocado**. ADR 0001–0003 y 0007: **estado sin cambios**.

## 3. Dual-write intencional (deuda conocida de Fase 1)

Los dos publishers de Application publican **después** del commit:

- `src/Orders/Ordo.Orders.Application/CreateOrderHandler.cs` → `SaveChangesAsync()` y luego `PublishAsync(...)`.
- `src/Inventory/Ordo.Inventory.Application/OrderCreatedHandler.cs` → `SaveChangesAsync()` y luego `PublishAsync(...)`.

**Ventana:** si el proceso cae (o el broker está caído) entre `SaveChangesAsync` y `PublishAsync`, el cambio de negocio queda persistido y el evento se pierde. No hay reintento ni recuperación: el downstream nunca se entera.

**Por qué no se corrige aquí:** la corrección es el Outbox de la Fase 2 (escritura de la fila en la misma transacción y relay con confirms). Parchearlo ahora duplicaría trabajo y contradiría `docs/roadmap.md` ("Out of scope: outbox..."). Está documentado en comentarios en el código y en este reporte.

## 4. Límites conocidos (por diseño de Fase 1)

| Límite | Consecuencia hoy | Se resuelve en |
|---|---|---|
| Sin Inbox | Duplicados solo se toleran por idempotencia natural (reserva por `OrderId`; transiciones repetidas ignoradas). Un duplicado puede republicar un evento. | Fase 2 |
| Sin DLQ ni retries por tiers | Fallo permanente: `nack` con `requeue=false` y el mensaje se descarta. Fallo transitorio: `nack` con requeue. | Fase 2 |
| Sin outbox | Dual-write (sección 3). | Fase 2 |
| Sin observabilidad | Sin trazas distribuidas ni métricas de outbox/DLQ. | Fase 5 |
| `PUT /inventory/stock/{productId}` sin autenticación | Endpoint de siembra solo para desarrollo local. | No planificado |
| ADR 0007 no implementada | `EventId`/`OccurredAtUtc` son `[JsonIgnore]`: el handler recibe el body deserializado con valores por defecto. Concretamente, `Reservation.OccurredAtUtc` se persiste como el default de `DateTimeOffset` (`0001-01-01`), no como la hora real del evento. | Fase 2 o 5 (decisión humana) |
| Decorators de ADR 0005 | Diseñados, sin clases decorator todavía. | Cuando aparezca el primer caso que los necesite |

## 5. Evidencia de los criterios "Done when" de Fase 1

| Criterio (`docs/roadmap.md`) | Evidencia | Resultado |
|---|---|---|
| Crear stock → crear orden → orden eventualmente `AwaitingPayment` | `Ordo.Orders.IntegrationTests.Phase1EndToEndTests.Create_stock_then_create_order_should_eventually_reach_awaiting_payment` | Pasa |
| Orden que excede stock → orden eventualmente `Cancelled` | `Phase1EndToEndTests.Create_order_exceeding_stock_should_eventually_reach_cancelled` | Pasa |
| Dos órdenes simultáneas por la última unidad → exactamente una reserva | `Ordo.Inventory.IntegrationTests.InventoryConcurrencyIntegrationTests.Two_simultaneous_orders_for_last_unit_should_result_in_exactly_one_reserved_and_one_rejected` | Pasa (ver caveat) |
| Unit tests de la máquina de estados, incluidas transiciones inválidas | `Ordo.Orders.Tests`: `RejectStock_should_reject_invalid_states`, `MarkStockReserved_should_reject_invalid_states`, `ConfirmPayment_should_require_awaiting_payment`, `CancelDueToPaymentFailure_should_require_awaiting_payment`, más idempotencia y validaciones | Pasa (22 tests) |
| Los architecture tests siguen pasando | `Ordo.ArchitectureTests` | Pasa (8 tests) |
| (slice 4) POST persiste y GET devuelve | `Ordo.Orders.IntegrationTests.OrdersApiIntegrationTests.Post_orders_should_persist_and_get_orders_by_id` | Pasa |

**Caveat de concurrencia:** el test de la última unidad valida PostgreSQL real y `xmin` con dos `DbContext` y una barrera, no dos peticiones HTTP concurrentes al endpoint completo. Es evidencia real de la capa de concurrencia, pero no sustituye un E2E HTTP de concurrencia si se exige ese nivel.

## 6. Comandos ejecutados y resultados reales (2026-12-01)

| Comando | Resultado |
|---|---|
| `git status --short --branch` | HEAD `6c82586`, 19 archivos staged, `main...origin/main` |
| `dotnet --version` | `10.0.203` (cumple ADR 0004) |
| `docker info` | **Falló inicialmente** (daemon apagado). Se abrió Docker Desktop; después `28.1.1` |
| `dotnet build Ordo.slnx -c Release` (pre-commit) | OK — 0 warnings, 0 errors |
| `dotnet format Ordo.slnx --verify-no-changes` (pre-commit) | OK |
| `docker compose -f deploy/docker-compose.yml up -d --wait` | `ordo-postgres`, `ordo-rabbitmq`, `ordo-mailpit` **healthy** |
| `dotnet restore Ordo.slnx` | OK (up-to-date) |
| `dotnet build Ordo.slnx -c Release --no-restore` | OK — 0 warnings, 0 errors |
| `dotnet test Ordo.slnx -c Release --no-build` | **77 passed, 0 failed, 0 skipped** |
| `dotnet format Ordo.slnx --verify-no-changes` | OK (exit 0) |

Desglose del test run:

| Proyecto | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| `Ordo.ArchitectureTests` | 8 | 0 | 0 | 8 |
| `Ordo.Messaging.Abstractions.Tests` | 5 | 0 | 0 | 5 |
| `Ordo.Orders.Tests` | 22 | 0 | 0 | 22 |
| `Ordo.Inventory.Tests` | 32 | 0 | 0 | 32 |
| `Ordo.Messaging.RabbitMq.Tests` | 6 | 0 | 0 | 6 |
| `Ordo.Orders.IntegrationTests` | 3 | 0 | 0 | 3 |
| `Ordo.Inventory.IntegrationTests` | 1 | 0 | 0 | 1 |
| **Total** | **77** | **0** | **0** | **77** |

Infra local usada: `postgres:16.16-alpine`, `rabbitmq:4.4.1-management-alpine`, `axllent/mailpit:v1.34.0` (`deploy/docker-compose.yml`).

## 7. Decisiones pendientes (gate humano)

> **Actualización 2026-12-01:** el humano aceptó las ADRs 0001, 0002, 0003 y 0007 con fecha 2026-12-01. Sus archivos se actualizaron a `Status: Accepted`. ADR 0007 sigue sin implementar. El checkbox del roadmap permanece sin marcar; solo el humano lo marca.

El agente **no** modificó el estado de ninguna ADR ni ningún checkbox del roadmap.

1. **ADR 0001** (monorepo con `.slnx`) — `Accepted` (2026-12-01).
2. **ADR 0002** (EDA con broker detrás de puertos) — `Accepted` (2026-12-01).
3. **ADR 0003** (outbox/inbox hechos a mano) — `Accepted` (2026-12-01).
4. **ADR 0007** (contexto de mensaje en handlers) — `Accepted` (2026-12-01), sin implementar; deja el gap de `OccurredAtUtc` descrito en la sección 4.
5. **Marcar o no la Fase 1** en `docs/roadmap.md`.

## 8. Desviaciones de los docs y conflictos reportados

- `docs/conventions.md` permitía `async void` para event handlers; `AGENTS.md` §8 lo prohíbe. Corregido en `docs/conventions.md` (gana `AGENTS.md`, como ordena su preámbulo).
- El criterio de Fase 2 "Application code must not change" (roadmap) no se podrá cumplir literalmente: el outbox exige mover `PublishAsync` antes de `SaveChangesAsync`. Ya está previsto como desviación en `.opencode/plan/phase-2-reliability.md` §2 y requerirá ADR.
- Nada más contradice `AGENTS.md` ni `docs/`.

## 9. Siguiente paso

Presentar este reporte al humano y esperar el gate: aceptar/rechazar ADRs, decidir el checkbox de Fase 1 y confirmar las decisiones abiertas de Fase 2 antes de tocar código de Fase 2.
