# Events-host telemetry: a write is one trace, through the queue, for every event store

**Status:** grilled 2026-11-30 (wizard, E1-E8 below) and built the same day on `feature/events-telemetry`. It follows
`aspire-telemetry-test` (template-projects#15, merged), which split this out as its D4.
**Owner of the decisions:** Kurt.

## Why

`aspire-telemetry-test` proved the API's telemetry at build time. Its spike found the events host has none
to prove: on Postgres + Marten with the local transport, `POST /widgets` and `POST /widgets/{id}/complete`
each give one bare server span. There is no Wolverine handler span, no event-store DB span, and no
`entity.type`/`entity.id`, and `WidgetCompletedV1Handler`'s log has no `trace_id`. Each events host calls only the
stock `AddServiceDefaults()`, which traces nothing but the app's own ActivitySource.

## Decisions (Kurt, 2026-11-30)

| # | Decision |
|---|---|
| E1 | **A create's trace** holds the server span, then Wolverine's handler span (`InvokeAsync` runs inline), then the event store's DB span(s). `entity.type` is on the server span; `entity.id` is on the handler span, because a create's id is born in the handler. The projection daemon is not in scope: it runs on its own schedule, outside the request's trace. |
| E2 | **The async hop stays in the trace.** `complete` publishes `widget-completed-v1` on the durable local queue, and `WidgetCompletedV1Handler`'s span and its log sit under the complete request's trace, not a linked one. It depends on Wolverine carrying trace context in envelope headers, which the spike must confirm. The local transport only; Service Bus and its Function stay out. |
| E3 | **Each events host's `Program.cs` adds its own tracing sources**: Wolverine, plus its store's DB tracing (Marten/Npgsql, Polecat/SQL Server, Fisher/SQLite). Not servicedefaults (base code naming add-on libraries, and double DB spans for the API's integrations), and no shared helper. |
| E4 | **`EntityScopeFilter` and `[EntityType]` move from template.api into servicedefaults**, beside the `EntityScope` they call. The API and every events host register the one filter. Two cases are in code: the create handler adds `entity.id` to its span and scope, and `WidgetCompletedV1Handler` opens `ForEntity("Widget", id)`. |
| E5 | **All three stores are proven by scaffolds before the PR**: postgres + marten (matrix row 6), sqlserver + polecat (row 7), sqlite + fisher (row 8), every suite green. If a store has no tracing hook at all (no ActivitySource and no instrumentation package), stop and ask Kurt; never drop its DB-span assertion silently. |
| E6 | **One AppHost per run.** The base `AppHostFixture` starts it with `Events__Enabled=true` in the environment (unread where there is no events branch). The events tests wait on the `events` resource themselves. `Events:Enabled` keeps its off-by-default for `aspire run`. |

| E7 | **Polecat gets real SQL spans from `OpenTelemetry.Instrumentation.SqlClient` 1.18.0** (stable, the 1.18 line), in the Polecat host only. Polecat's own `TrackConnections` gives only an Internal `polecat.save_changes` with no `db.system`, which App Insights shows as in-process work, not a SQL dependency. |
| E8 | **Database calls are traced only inside a request or a message.** Each store's DB tracing drops a command with no parent span (Npgsql's `FilterCommands` on the data source Marten is handed; SqlClient's `Filter` on Polecat), and Marten's own `Marten` source stays off (its spans are the daemon's). The spike saw about 45 polling root traces a minute on an idle Marten host (about 60,000 a day per preview). An idle-AppHost test asserts no polling traces. The daemon's projection work is then untraced, consistent with E1. |

## Spike results (2026-11-30, workspace AppHost, `Events__Enabled=true`, local transport)

| Store | Sources added | Create trace | Complete trace | DB span |
|---|---|---|---|---|
| Marten | `Wolverine`, `Marten`, `Npgsql` | (crowded out by noise) | server → `CompleteWidget` → Npgsql spans → `send` → `widget-completed-v1` | `Client`, `db.system=postgresql` |
| Fisher | `Wolverine`, `Fisher` | server → `CreateWidget` → `fisher.save_changes` | as Marten | `Client` `fisher.save_changes`, `db.system=sqlite` |
| Polecat | `Wolverine`, `Polecat` (+ `TrackConnections`) | server → `CreateWidget` → `polecat.save_changes` | as Marten | only `Internal` `polecat.save_changes` (hence E7) |

- **E2 holds on all three:** Wolverine carries the trace through the durable local queue, and `WidgetCompletedV1Handler`'s
  log carries the request's `trace_id`.
- **Noise (hence E8):** with `Npgsql` and `Marten` on, the daemon's high-water polling and Wolverine's durability
  polling are root traces (`eventstore`, `marten.daemon.highwatermark`), about 45 a minute when idle.
- **SQL Server 2025 needs more than `aspire wait`'s 120 s default** on a cold start. The fixture waits with `--timeout 600`.
- No ActivitySource in `Microsoft.Data.SqlClient` or `Microsoft.Data.Sqlite` (diagnostic events only).

## Steps (each red, then green)

1. **Spike** on the workspace (Marten), written into this spec:
   - the source names Wolverine, Marten/Npgsql, Polecat and Fisher emit;
   - whether SQL Server and SQLite DB spans need an instrumentation package;
   - whether Wolverine's local durable queue carries the trace (E2);
   - the span `kind` and attributes the handler and DB spans carry in `aspire otel` JSON.
2. **The tests first.** `EventsTelemetryTests` live in `event-project/tests/template.events.apphost` and are copied by
   stage.ps1 into `tests/<name>.apphost.tests` (as it copies `platform.events.tftest.hcl`). The workspace adds the file to
   `template.apphost.tests` with a link or conditional, decided in the spike. They cover:
   - a create is one trace: server → handler (with `entity.id`) → DB span;
   - a complete's queued handler span and its log sit under the request's trace, with `entity.id`;
   - the fixture sets `Events__Enabled=true` (E6).

   Red on Marten.
3. **E4:** move the filter and the attribute; the API suite stays green; the events controller gets `[EntityType("Widget")]`.
4. **E3:** each host's tracing sources. Green on Marten.
5. **Polecat and Fisher:** run the tests red on each (`Database__Provider=sqlserver|sqlite`, `Events__Enabled=true`), then green.
6. **Scaffold proof:** rows 6, 7 and 8 of the templating matrix, every suite. Then the PR.

## As built (2026-11-30)

- **Tests:** `event-project/tests/template.apphost.tests/EventsTelemetryTests.cs`, linked into the workspace's AppHost suite
  by a `<!--#if includeEvents...-->` item that `stage.ps1` strips from the base (left in, its undefined symbols make
  `dotnet new` throw on the csproj), and copied by `stage.ps1` into aspire-events' `tests/template.apphost.tests/`.
  The fixture sets `Events__Enabled=true` and waits with `--timeout 600`. Shared JSON helpers are in `OtelJson.cs`.
  - A create is one trace: the server span with `entity.type`/`entity.id`, then the `CreateWidget` handler, then a DB span.
  - A complete keeps the `widget-completed-v1` handler span, a DB span, and the handler's log (with `entity.id`) in its trace.
  - An idle 20 s window exports no polling trace: none whose root is a DB call, and no `highwatermark` trace.
- **E3/E7/E8, per host:**
  - Marten: `AddSource("Wolverine", "Npgsql")`, with Marten handed an `NpgsqlDataSource` whose command and batch filters
    require a current Activity.
  - Polecat: `AddSource("Wolverine")` plus `AddSqlClientInstrumentation(Filter = Activity.Current?.Parent is not null)`.
    The filter runs with the command's own span current.
  - Fisher: `AddSource("Wolverine", "Fisher")`. Fisher doesn't poll when idle.
- **E4:** `EntityScopeFilter` and `EntityTypeAttribute` moved to servicedefaults, in `Microsoft.Extensions.Hosting`, which the
  Web SDK imports implicitly, so no host needs a using. All four hosts register the filter.
- **Departures from the grill:**
  - **A create's `entity.id` is on the server span.** E1 said the handler span. The controller opens `ForEntity` after
    `InvokeAsync` returns the new id, which tags the request span; that's where the API has it too.
  - **The queued handler's type is the literal `"Widget"`, not `nameof(Widget)`.** The Functions consumer links that file
    without the domain. The resource rename rewrites the literal all the same.

- **Found by the scaffold proof (pre-existing):** an events scaffold didn't build. `WidgetCompletedV1Handler` called
  `LogInformation`, and since `structured-logging` a scaffold's single `Directory.Build.props` makes CA1848 an error.
  The workspace missed it because event-project has its own build props. The log is now a `[LoggerMessage]`. A follow-up
  would give event-project the same CA1848/CA2254 rule, so the workspace catches the next one.
- Two comments in the events csproj files still name `event-project/` and `base-project/` in a scaffold. They're older than
  this spec and out of its scope.

### Red, then green

| Test | Red | Green |
|---|---|---|
| create / complete (Marten) | no trace matched: no handler span, no entity fields | E3 + E4 |
| polling (Marten) | `eventstore` root traces | E8 Npgsql filter |
| polling (Polecat) | SqlClient root traces of Wolverine's and Polecat's polling | E8 SqlClient filter |
| create / complete DB span (Fisher) | `"Fisher"` source removed on purpose | restored |
| create / complete DB span (Polecat) | SqlClient instrumentation removed on purpose | restored |
| create entity.id, handler log entity.id | both `ForEntity` scopes removed on purpose | restored |

## Not in scope

- The projection daemon's spans (E1).
- The Service Bus transport and the Function (E2).
- The browser.
