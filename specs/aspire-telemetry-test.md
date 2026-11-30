# Telemetry proven at build time: an AppHost test on Aspire's own telemetry, and /alive probes

**Status:** grilled 2026-11-30, building on `feature/alive-probes`. It comes after `structured-logging`
(template-projects#14, merged) and before factory spec 26, which it slims.
**Owner of the decisions:** Kurt.

## Why

Telemetry has only ever been proven after a deploy. J-043 ran hand KQL against a preview's Application
Insights, and factory spec 26 planned to make that a standing `factory check telemetry`. That proof is
late, slow and costs a preview. Aspire already collects every resource's OTLP locally in its dashboard,
and since 13.2 the CLI reads it back: `aspire otel traces|logs|spans --format Json`. A scaffold can
prove its instrumentation in `dotnet test`, before a branch ever reaches Azure.

The probe fix rides along. Container Apps probes hit `/openapi/v1.json` every 10 s. That path is
traced, so the probes flood Application Insights' Transactions (seen on J-043).

## Decisions (Kurt, 2026-11-30)

| # | Decision |
|---|---|
| D1 | One spec and one PR, with `/alive` first. |
| D2 | The proof is an xUnit test that **drives the `aspire` CLI**: `aspire start --isolated`, then the read, then `aspire otel ... --format Json`, then `aspire stop`. `Aspire.Hosting.Testing` was the first choice, but `CreateAsync<T>` needs an AppHost *project* type, and this AppHost is the file-based `.aspire/apphost.cs`, kept that way so `aspire run` never pulls the MAUI workload. Driving the CLI tests the real AppHost unchanged. |
| D3 | It proves a server trace and its logs: one trace holds the API's server span, carrying `entity.type`/`entity.id`, and a DB client span; a log under that trace carries `entity.id`. No browser. |
| D4 | It covers the API. The events host was in scope (local transport only), but the spike found it has no telemetry to prove yet (see below), so **Kurt split it out (2026-11-30)**: the events host's instrumentation and its AppHost test are the next template spec. |
| D5 | It runs on the scaffold's own database provider, so it needs Docker for Postgres and SQL Server. |
| D6 | It lives in its own project, `tests/template.apphost.tests` (`Category=AppHost`), so `tests/<name>.api.tests` stays Docker-free. With no Docker or no `aspire` CLI it **fails** loudly; it never skips. |
| D7 | SQLite gets a DB span too. The SQLite branch registers a plain `UseSqlite` with no instrumentation (Postgres and SQL Server get theirs from their Aspire client integrations). `OpenTelemetry.Instrumentation.EntityFrameworkCore` (beta-only upstream; `1.18.0-beta.1`, matching OpenTelemetry 1.18) is added **in the SQLite branch of `PersistenceConfigurator`**, not in servicedefaults, where it would put a second EF span under the integrations' own on the other two providers. |
| D8 | Container app probes hit `/alive`, mapped in every environment and already excluded from tracing; never `/health` (it includes the database) or `/openapi/v1.json` (it is traced). |
| D9 | Factory spec 26 stays, slimmed: the preview check proves only the Azure wiring (one small KQL query: a request arrived), and canary keeps it. |

## Spike results (2026-11-30, aspire CLI 13.5.1, workspace AppHost on SQLite)

- `aspire start --isolated --apphost .aspire/apphost.cs --format Json` returns once the AppHost is up, with
  JSON `{ appHostPid, dashboardUrl, logFile, ... }`. Arguments after `--` reach the AppHost
  (`-- --Database:Provider=sqlite` worked).
- `aspire wait api --apphost ...` blocks until the resource is healthy (101 s cold, including the build).
- `aspire describe api --format Json` gives `resources[0].urls[].url`, the proxied endpoint. Use its origin.
- `aspire otel traces api --format Json -n N` gives a flat array of
  `{ traceId, title, spans: [{ kind, name, source, attributes{...} }] }`, with attribute values as strings.
  `GET Widgets/6` gave one server span with `url.path`, `entity.type=Widget` and `entity.id=6`, and **no DB span**
  (hence D7).
- `aspire otel logs api --format Json` gives `[{ message, severity, resourceName, attributes{...} }]`, with `--trace-id`.
  "Widget found" is Debug, below the default level, so the test reads a **miss** ("Widget not found",
  Information, which still queries the database and still carries `entity.id`).
- `aspire stop --apphost ...` stops it.
- Environment variables reach the AppHost's configuration, so `Database__Provider=sqlite dotnet test ...` runs the
  suite against SQLite in this workspace (a scaffold has only its own provider).
- **The events host** (Postgres + Marten, `Events__Enabled=true`, local transport): `POST /widgets` and
  `POST /widgets/{id}/complete` each give one bare server span. There is no Wolverine handler span, no Marten or
  Npgsql DB span, and no `entity.type`/`entity.id`. `WidgetCompletedV1Handler`'s log carries no `trace_id`, so the
  local-queue hop drops the trace. That is the next spec's work (D4).

## Steps (each red, then green)

1. **/alive** (D8). Tests: `Alive_IsServedOutsideDevelopment` in the API suite, and `the_api_probes_alive` /
   `the_events_app_probes_alive` in the IaC suite. `MapDefaultEndpoints` maps `/alive` unconditionally, and
   `api_probe_path = "/alive"`. Comments, `IaC/README.md`, and the boot-strap-app and deploy-app skills follow.
2. **The AppHost test project** (D2, D3, D5, D6). `base-project/tests/template.apphost.tests` holds:
   - `AspireCli`, which runs the CLI and returns stdout;
   - `AppHostFixture`, which runs start, wait and describe once per run, and stop on dispose;
   - `ApiTelemetryTests`, with three tests:
     - a miss on `/Widgets/{id}` gives a trace with the server span (`entity.id`) and a DB client span;
     - the miss logs "Widget not found" under that trace with `entity.id`;
     - no trace exists for `/health` or `/alive` (the AppHost's health check polls `/health`).

   It references no project, so the test project itself needs neither Docker nor a build of the API.
   It is added to `template.slnx` and ships with aspire-base.
3. **SQLite DB span** (D7). Red on SQLite first: the trace test above, run against a sqlite AppHost. Then servicedefaults'
   tracing adds the EF Core instrumentation.
4. ~~The events host~~: split out to its own spec (D4).
5. **Skills and templating.** boot-strap-app and enhance-app run `dotnet test tests/<name>.apphost.tests` (Docker
   and the aspire CLI required). The templating README's verification matrix adds the AppHost suite.
6. **Scaffold proof.** Rows 1 (postgres), 2 (sqlserver) and 3 (sqlite) of the templating matrix, with every
   suite green. Then the PR.

## Red, then green (2026-11-30)

| Test | Red | Green |
|---|---|---|
| `Alive_IsServedOutsideDevelopment` | 404: `/alive` was Development-only | mapped in every environment |
| `the_api_probes_alive`, `the_events_app_probes_alive` | probes on `/openapi/v1.json` | `api_probe_path = "/alive"` |
| `A_read_is_one_trace_with_its_entity_and_a_database_span` | SQLite: no DB span | EF Core instrumentation in the SQLite branch |
| `A_read_logs_under_its_trace_with_the_entity_id` | Serilog's forwarder to OpenTelemetry removed on purpose | restored |
| `Health_and_alive_are_never_traced` | `/alive` dropped from the tracing filter on purpose | restored |

## Next template spec

- Events host telemetry (D4): Wolverine and event-store tracing for Marten, Polecat and Fisher, an entity scope, the trace
  carried through the local queue, and `EventsTelemetryTests` in `tests/template.apphost.tests`, shipped by aspire-events.

## Factory follow-ups (not in this spec)

- The spec-writer's gate lines add `dotnet test tests/<name>.apphost.tests` (or the solution test, which includes it).
- Rewrite spec 26 to D9.
- `approve` should refuse a gate line containing `\"` (J-042).

## Not in scope

- The browser chain (documentLoad → fetch through `/api/otel`). It was proven live on J-043, and Playwright is not in the template.
- The Service Bus transport and its Function.
- The events host (D4, next spec).
