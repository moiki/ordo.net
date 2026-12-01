# Reporte de avance — Fase 1 / Slice 5b

- **Fecha**: 2026-11-27
- **Repo**: `/Users/moisesreyes/develop/ordoPlatform`
- **HEAD base**: `6c82586` (`docs: add solution navigation guide`)
- **Rama**: `main`
- **Alcance**: revisión slice 5 + implementación slice 5b (absorbe slice 6). **No se avanzó a Slice 7. No se marcó roadmap. Sin commits creados en esta sesión.**

> Este reporte es una instantánea de trabajo. No es normativo: `AGENTS.md` y `docs/` mandan.

## 1. Resumen ejecutivo

Se completó la puerta de revisión de Slice 5 (ronda 2) y, con aprobación explícita del humano, se implementó **Slice 5b** según el plan aprobado. El resultado cierra los gaps de integración/concurrencia de Fase 1 que estaban pendientes en roadmap, corrige el estado estático mutable en tests RabbitMQ, y deja borradores/ajustes de documentación para decisión humana.

Estado de validación al cierre: **build OK, format OK, 77 tests OK, 0 fallos**.

## 2. Decisiones aprobadas por el humano

1. **Opción 1**: Slice 5b absorbe Slice 6; después continúa Slice 7.
2. **Incluir** corrección de estado estático mutable en `RabbitMqAdapterTests`.
3. **Incluir** borrador ADR 0007 (Proposed, no implementado).
4. **Commits de docs separados** de commits de código/tests (cuando se creen commits).

## 3. Comandos ejecutados y resultados reales

### Revisión (ronda 2)

| Comando | Resultado |
|---|---|
| `dotnet restore Ordo.slnx` | OK |
| `dotnet build Ordo.slnx -c Release --no-restore` | OK — 0 warnings, 0 errors |
| `dotnet test Ordo.slnx -c Release --verbosity minimal` (sin `--no-build`) | OK — 73/0/0 |
| `dotnet format Ordo.slnx --verify-no-changes` | OK |

### Implementación Slice 5b

| Comando | Resultado |
|---|---|
| `dotnet test tests/Ordo.Messaging.RabbitMq.Tests -c Release --verbosity minimal` | OK — 6/0/0 |
| `dotnet build tests/Ordo.Orders.IntegrationTests -c Release` | OK |
| `dotnet test tests/Ordo.Orders.IntegrationTests -c Release --verbosity minimal` | OK — 3/0/0 |
| `dotnet test tests/Ordo.Inventory.IntegrationTests -c Release --verbosity minimal` | OK — 1/0/0 |
| `dotnet format Ordo.slnx --verify-no-changes` | OK |
| `dotnet test Ordo.slnx -c Release --verbosity minimal` | OK — 77/0/0 |

### Conteo final por proyecto

| Proyecto | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| `Ordo.Messaging.Abstractions.Tests` | 5 | 0 | 0 | 5 |
| `Ordo.Orders.Tests` | 22 | 0 | 0 | 22 |
| `Ordo.Inventory.Tests` | 32 | 0 | 0 | 32 |
| `Ordo.Messaging.RabbitMq.Tests` | 6 | 0 | 0 | 6 |
| `Ordo.ArchitectureTests` | 8 | 0 | 0 | 8 |
| `Ordo.Inventory.IntegrationTests` | 1 | 0 | 0 | 1 |
| `Ordo.Orders.IntegrationTests` | 3 | 0 | 0 | 3 |
| **Total** | **77** | **0** | **0** | **77** |

## 4. Cambios realizados

### 4.1 Documentación

- `AGENTS.md` — §5 layout actualizado para listar los 5 proyectos de test reales existentes antes de 5b; mantiene reglas existentes.
- `docs/NAVIGATION.md` — banner de instantánea (`6c82586`, 2026-11-27, no normativo); “verificado en vivo” reformulado como “verificado manualmente; aún sin cobertura automatizada”; aclarado que DLQ/retry completo sigue pendiente de Fase 2.
- `docs/plans/phase-1.md` — actualizado a estado con slice 5b aprobado/en progreso, absorbe slice 6; riesgos/notas abiertos actualizados.
- `docs/adr/0007-message-context-for-integration-handlers.md` — **nuevo borrador Proposed**, no implementado.
- `docs/reports/phase-1-slice-5b-progress-2026-11-27.md` — este reporte.

### 4.2 Código/tests

- `tests/Ordo.Messaging.RabbitMq.Tests/RabbitMqAdapterTests.cs` — eliminado estado `static` mutable en `RecordingHandler`/`TransientHandler`; handlers ahora por instancia, inyectados por DI en cada test.
- `src/Orders/Ordo.Orders.Api/Program.cs` — agregado `public partial class Program;` para `WebApplicationFactory`.
- `src/Inventory/Ordo.Inventory.Api/Program.cs` — agregado `public partial class Program;`.
- `Directory.Packages.props` — agregado `Microsoft.AspNetCore.Mvc.Testing` 10.0.15 y `Testcontainers.PostgreSql` 4.17.0 (CPM).
- `Ordo.slnx` — agregados `Ordo.Orders.IntegrationTests` y `Ordo.Inventory.IntegrationTests`.

### 4.3 Nuevos proyectos de integración

#### `tests/Ordo.Orders.IntegrationTests/`
- `Ordo.Orders.IntegrationTests.csproj`
- `README.md`
- `IntegrationInfrastructure.cs`
- `OrdersApiIntegrationTests.cs`
- `Phase1EndToEndTests.cs`

#### `tests/Ordo.Inventory.IntegrationTests/`
- `Ordo.Inventory.IntegrationTests.csproj`
- `README.md`
- `IntegrationInfrastructure.cs`
- `InventoryConcurrencyIntegrationTests.cs`

## 5. Cobertura agregada contra criterios Fase 1

| Criterio roadmap Fase 1 | Evidencia | Estado |
|---|---|---|
| Integration test: crear stock → crear orden → orden llega eventualmente a `AwaitingPayment` | `Phase1EndToEndTests.Create_stock_then_create_order_should_eventually_reach_awaiting_payment` | Cubierto por test de integración (pasó) |
| Integration test: orden que excede stock → orden eventualmente `Cancelled` | `Phase1EndToEndTests.Create_order_exceeding_stock_should_eventually_reach_cancelled` | Cubierto por test de integración (pasó) |
| Concurrency test: dos órdenes simultáneas por la última unidad → exactamente una reserva tiene éxito | `InventoryConcurrencyIntegrationTests.Two_simultaneous_orders_for_last_unit_should_result_in_exactly_one_reserved_and_one_rejected` | Cubierto a nivel DB real con `xmin` (pasó); ver caveat |
| Orders persistence/HTTP slice gap (POST/GET/migración) | `OrdersApiIntegrationTests.Post_orders_should_persist_and_get_orders_by_id` | Cubierto (pasó) |

## 6. Hallazgos y gaps abiertos

- **ADR 0007 gap sigue sin implementar**: `RabbitMqConsumerHost` despacha el body deserializado; `EventId/OccurredAtUtc` `[JsonIgnore]` llegan como defaults al handler. ADR 0007 queda como Proposed.
- **ADR 0001-0003** siguen `Proposed`; aceptación humana pendiente.
- **Fase 1 no cerrada formalmente**: faltan Slice 7 (READMEs/proyectos nuevos si aplica, reporte dual-write/límites, comandos finales) y revisión humana final; **no marcar roadmap**.
- **Caveat concurrencia**: el test de última unidad valida concurrencia real Postgres/xmin con dos DbContexts y barrera; no ejercita el endpoint/handler completo vía HTTP+RabbitMQ en el mismo escenario. Es evidencia real de `xmin`, pero no reemplaza una prueba E2E de concurrencia si se exige ese nivel.
- **`docs/plans/phase-1.md`** estaba `AM` (no rastreado/modificado en working tree según sesión previa) y contiene el plan; decidir si se commitea.
- **`docs/.DS_Store`** existe en repo/docs localmente (archivo no deseable normalmente); no tocado.

## 7. Riesgos controlados / residuales

| Riesgo | Control aplicado | Residual |
|---|---|---|
| Flakiness async E2E | Polling con timeout, DB/exchange únicos por test, sin sleeps | Tiempos mayores; timeout mal calibrado podría flakear bajo carga |
| Colisión entre tests integración | Sufijos GUID para DB/exchange; fixtures Testcontainers | Mayor costo de setup |
| Concurrencia “falsa” | Postgres real + dos DbContexts + barrera + aserción de invariantes | No es E2E HTTP; valida capa DB/concurrencia |
| Docker ausente | No se ocultó; tests de integración requieren Docker | CI/entorno sin Docker no podrá ejecutar integración |
| Scope creep a Phase 2 | No se implementó Outbox/Inbox/DLQ/ADR 0007 | Gaps de Phase 2 siguen presentes por diseño |

## 8. Commits propuestos (no ejecutados)

Separación solicitada por el humano (docs separados):

1. `docs: update navigation snapshot and agents test layout`
   - `AGENTS.md`
   - `docs/NAVIGATION.md`
2. `docs(adr): propose message context for integration event handlers`
   - `docs/adr/0007-message-context-for-integration-handlers.md`
3. `docs(plan): update phase 1 plan for slice 5b absorbing slice 6`
   - `docs/plans/phase-1.md`
4. `docs(report): add phase 1 slice 5b progress report`
   - `docs/reports/phase-1-slice-5b-progress-2026-11-27.md`
5. `test(messaging): make rabbitmq test handlers instance-scoped`
   - `tests/Ordo.Messaging.RabbitMq.Tests/RabbitMqAdapterTests.cs`
6. `test(integration): add phase 1 orders and inventory integration coverage`
   - `Directory.Packages.props`
   - `Ordo.slnx`
   - `src/Orders/Ordo.Orders.Api/Program.cs`
   - `src/Inventory/Ordo.Inventory.Api/Program.cs`
   - `tests/Ordo.Orders.IntegrationTests/*`
   - `tests/Ordo.Inventory.IntegrationTests/*`

> Nota: los commits no deben crearse sin instrucción explícita del humano. Ajustar agrupación si prefiere otro corte.

## 9. Siguiente paso recomendado (pendiente de aprobación)

**Slice 7 (close-out Fase 1)**, sin marcar roadmap:
- Revisar/crear READMEs faltantes de proyectos nuevos de integración si se requiere por convención.
- Redactar reporte final Fase 1: dual-write intencional, límites conocidos, evidencia “Done when”.
- Ejecutar comandos finales de validación y entregar reporte para decisión humana.
- Decidir aceptación de ADR 0001-0003 / ADR 0007.
