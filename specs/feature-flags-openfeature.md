# Feature flags: OpenFeature in every scaffold, read from Table Storage

**Status:** grilled 2026-12-03, not built. Branch `feature/feature-flags`. Template spec A of 2 (B is
`appservice-free-hosting.md`). Coordinated by ai-factory roadmap spec 28, which runs after 27.
**Owner of the decisions:** Kurt.

## Why

The factory merges features as soon as the gate is green and a human accepts them. Today nothing lets a merged
feature ship dark, so a half-finished feature has to stay on a branch or go live. Kurt wants feature flags on the
open standard, [OpenFeature](https://openfeature.dev/specification/), in every scaffolded app. They should be
managed from an admin app, `kamabery/flagboard`, that the factory builds (roadmap 28). This spec is the app side:
how a scaffold declares, reads and reports flags. It has to stand alone, because it ships before flagboard exists.

## Decisions (Kurt, 2026-12-03)

| # | Decision | Not chosen |
|---|---|---|
| F2 | **Apps read Table Storage directly.** A custom OpenFeature provider in servicedefaults reads through the app's managed identity, with a TTL cache (default 30 s). The admin app only writes, so an app never depends on flagboard at runtime. | OFREP served by flagboard (every app would depend on an F1 app that has no always-on); flagd + JSON in Blob |
| F4 | **v1 is boolean flags per app × environment** (`preview`, `dev`, `staging`, `prod`) plus a code default. The OpenFeature API is complete, but the provider resolves only booleans. Other types return the default with `TYPE_MISMATCH`. | User targeting; variants and percentage rollouts |
| F7 | **UI flags go through the API.** `GET /api/flags` returns the evaluated booleans for the caller's environment (the `/api/otel` relay pattern). React uses `@openfeature/react-sdk` with a small provider that calls it, and Blazor calls it through the API client. The browser never touches storage. | Server-side only in v1 |
| F8 | **Flags are code-first.** Each scaffold has a `flags.json` manifest at the repo root (`key`, `description`, `default`, `owner`, `created`). A register step adds any new key to the store with the manifest default and never overwrites a value a human set. Flagboard toggles flags and does not create them. | Flags created in the admin UI; both |
| F9 | **One central storage account, one table per app.** Table name `flags<resourceLower>`, PartitionKey = environment, RowKey = flag key, a `Enabled` bool column. The app's identity gets **Storage Table Data Reader scoped to its own table**. | One shared table (RBAC can't scope it down); each app owning its own table |
| F10 | **Previews read the shared `preview` environment**, falling back to the manifest default. The register step writes a new flag ON in `preview` and OFF everywhere else, so the approver and Kurt see the job's feature on its preview. | A `j<NNN>` environment per preview; manifest defaults only |
| F11c | **Evaluations are on the trace.** The OpenFeature OTel hook records a `feature_flag.evaluation` event (`feature_flag.key`, `feature_flag.result.variant` / value, `feature_flag.provider.name`) on the current span. The structured-logging conventions get a `feature_flag.key` line. | Metrics only |
| F13 | **A scaffold works with no flag store.** With `Flags:TableEndpoint` unset, the provider is manifest-only (code defaults). The AppHost runs **Azurite** (`AddAzureStorage(...).RunAsEmulator().AddTables(...)`) and runs register against it, so local runs read real rows. Flagboard's Terraform owns the central account, and a scaffold's IaC takes its endpoint as an optional variable. | The factory's previews platform owning the account; the template bootstrap owning it |

## Scope

### In

1. **Packages** (`Directory.Packages.props`, current stable): `OpenFeature`, `OpenFeature.Hosting` (DI), the
   OpenFeature OTel hook (built-in `TraceEnricherHook`, or `OpenFeature.Contrib.Hooks.Otel` if the SDK has none; the
   spike decides and the build notes record which), and `Azure.Data.Tables`. Web: `@openfeature/web-sdk`,
   `@openfeature/react-sdk`.
2. **`template.servicedefaults`**: `AddFeatureFlags()` registers OpenFeature, picks `TableFlagProvider` or
   `ManifestFlagProvider` from config, and adds the OTel hook. `IFlagManifest` reads `flags.json` (copied to output).
   `TableFlagProvider` takes `TableClient` through DI (`DefaultAzureCredential`, or Azurite's connection string in
   Aspire) and caches per environment for the TTL. A store error or timeout returns the manifest default with
   `ErrorCode.ProviderNotReady` / `General`, logs once per TTL, and never throws into a request.
3. **Environment**: `Flags:Environment` from config. IaC sets it (`preview` for `j<NNN>`, else the env name), and the
   AppHost sets `dev`.
4. **Register step**: `flags register` (a small console verb in `template.api` or a `tooling` script; the spike picks
   whichever runs both in the AppHost and from IaC's deploy without PowerShell). It upserts missing keys only:
   `preview` = true, every other environment = the manifest default. It needs Storage Table Data Contributor on
   that table, which goes to the deploy identity, never to the app's own identity.
5. **`/api/flags`**: a controller that returns `{ key: bool }` for every manifest key, evaluated server-side with the
   caller's evaluation context (`enduser.id` when signed in, for F4's later targeting). React gets `ApiFlagProvider` plus an
   `<OpenFeatureProvider>` in the app root. Blazor gets an `IFlagClient` over the API client.
6. **A sample flag** wired through the Widget slice (`widgets.bulk-complete` or similar, default false), so every
   scaffold shows the pattern once: a manifest entry, a server check, a UI check and a test each way.
7. **IaC**: optional `flags_table_endpoint` / `flags_table_name` variables. When set, it creates the role assignment of
   the app identity → Table Data Reader on that table, and sets the app settings. When unset, nothing is created and
   the app runs manifest-only.
8. **Docs**: `docs/` gets a flags page (manifest, register, environments, cleanup when a flag is retired). The
   CLAUDE.md/agent guidance gets one line: a feature behind a flag adds its key to `flags.json` and tests both states.

### Out

- Flagboard itself (roadmap 28), targeting rules, variants, rollouts, OFREP, and flag cleanup automation.
- The factory's `factory check flags` gate (roadmap 28 F11b). This spec only makes `flags.json` the thing it checks.

## Tests (each seen red, then green)

- Unit (`template.servicedefaults.tests`, NSubstitute + AutoFixture): manifest parsing (bad JSON, a duplicate key);
  the Table provider gives a stored value, a missing row gives the manifest default, a store exception gives the default plus an error
  code, a non-boolean type gives `TYPE_MISMATCH`, and the cache serves within TTL and refreshes after it; the
  manifest-only provider; register's upsert-missing-only (a value set by a human survives); preview-on rule.
- API: `/api/flags` returns every manifest key; the sample flag's endpoint behaves in both states.
- AppHost (the `aspire-telemetry-test` fixture): with Azurite, a register run then a read sees the stored value; the
  request's span carries a `feature_flag.evaluation` event with `feature_flag.key`.
- React (Vitest): `ApiFlagProvider` resolves from a stubbed `/api/flags`, and the sample UI shows/hides.
- `terraform test`: variables unset → no role assignment; set → one assignment scoped to the table.
- Every row of the scaffold matrix stays green (all DB providers, React and Blazor).

## Done when

- A fresh scaffold runs under Aspire with Azurite and toggles the sample flag by editing its table row (Azure Storage
  Explorer), with no restart beyond the TTL.
- A scaffold with no flag store runs manifest-only, and every suite is green.
- A trace in the Aspire dashboard shows the `feature_flag.evaluation` event.
- PR merged in template-projects. The live check against the central account waits for flagboard (roadmap 28).

## Risks

- **OpenFeature .NET hook naming moves between versions.** Pin it, and record the version in the build notes.
- **Azurite in the AppHost adds startup time** to every AppHost test run. Measure it; if it costs more than ~10 s, gate it on a config switch.
- **A register step in deploy order**: it must run after the table exists (flagboard) and before the app reads. With no
  table, it skips with a note; it never fails a deploy.

## Build notes

**A1, spike (2026-12-04).**
- **Packages (current stable):** `OpenFeature` 2.14.2 and `OpenFeature.Hosting` 2.14.2 (DI), `Azure.Data.Tables` 12.13.0;
  in the AppHost `Aspire.Hosting.Azure.Storage` 13.5.1, matching the AppHost SDK 13.5.1 (not the 17.x line). Web:
  `@openfeature/web-sdk` 1.10.0 and `@openfeature/react-sdk` 1.4.1 (peer `@openfeature/core` ^1.12.0, React >= 16.8).
- **The OTel hook is built in:** OpenFeature 2.14.2 ships `TraceEnricherHook` (and `MetricsHook`), so no contrib
  package. `OpenFeature.Contrib.Hooks.Otel` 0.2.1 is the older hook with older names (`feature_flag.variant`,
  `feature_flag.provider_name`); not used. 2.14.2's names: event `feature_flag.evaluation`, with `feature_flag.key`,
  `feature_flag.result.value`, `feature_flag.result.variant`, `feature_flag.result.reason`, `feature_flag.provider.name`
  (and `feature_flag.context.id`, `feature_flag.set.id`, `feature_flag.version`, `error.type`, `feature_flag.error.message`).
  These are what ai-factory's SRE agent queries (roadmap 28 step 3). Whether `feature_flag.result.value` is on the
  event by default, or only through `TraceEnricherHookOptions`, is proven by A3's AppHost test. The providers also
  set the variant (`on` / `off`), so `feature_flag.result.variant` is there either way.
- **Register is a verb on the API:** `dotnet run --project src/<name>.api -- flags register` (or the published dll
  with the same arguments). It reads `flags.json` and `Flags:TableEndpoint` / `Flags:TableName` (or the AppHost's
  table connection), signs in with `DefaultAzureCredential`, upserts missing rows only, and exits. The AppHost runs
  it as a second resource from the same project; deploys (ai-factory roadmap 28 step 4, `deploy.yml`) run it with
  the deploy identity. No PowerShell, no Node. It never runs at API startup: the app's own identity is a Reader (F9).
- **`flags.json` is a JSON array** of `{ key, description, default, owner, created }`, the shape ai-factory's
  `factory check flags` checks (roadmap 28 step 1).
- **Unit tests go in `template.api.tests`**, not a new `template.servicedefaults.tests` project (Kurt, 2026-12-04):
  no new project to wire through templating.

**A4 (2026-12-04).**
- **The sample flag is `widgets.low-stock-filter`**, not `widgets.bulk-complete`: the Widget slice is read-only, so there
  is nothing to complete. `GET /Widgets?lowStockOnly=true` filters to low stock only while the flag is on; off, the
  parameter is ignored. `GET /api/flags` returns every manifest key evaluated on the server, with the caller's
  `enduser.id` as the targeting key when signed in.
- **The evaluation event, seen in the AppHost:** `feature_flag.evaluation` with `feature_flag.key`,
  `feature_flag.result.value` (on by default, no option needed), `feature_flag.result.variant`, `feature_flag.result.reason`
  and `feature_flag.provider.name`. What ai-factory's SRE rule queries holds.
- **`aspire otel traces` prints no span events**; `aspire export` writes the spans as OTLP JSON with them, so the
  AppHost test reads the export.

**A5 (2026-12-04).**
- **React:** `ApiFlagProvider` (lib/flags.ts) reads `/api/flags` once when OpenFeature starts it, after `initAuth`, so
  the token is on the call; an unreachable API leaves every flag at its default. `useLowStockFilter` owns the sample:
  the toggle exists only while the flag is on, and it filters the live query's rows on the client (the collection
  already holds every widget; a second query key would buy nothing). The render test needs a DOM, so
  `@testing-library/react` and `jsdom` came in as dev dependencies, for that one file (`// @vitest-environment jsdom`).
- **Blazor:** `IFlagClient` (Abstractions) and `ApiFlagClient`, asked on every load, not cached: the server already
  caches the store. The VM passes `lowStockOnly` to the API, which enforces the flag again.
- **Blazor drops `aria-pressed="false"`** (a false bool attribute is not rendered), so the new toggle writes the string.
  The density toggle has the same gap; not fixed here.
- **`factory check flags` on the scaffold** fails on test files that use made-up keys (`a.flag`, `not-declared`, ...).
  The fix belongs in the factory (spec 28 step 1: skip test files), not in the tests.
- **`dotnet refitter`** says "run dotnet tool restore" even after a successful restore when NUGET_PACKAGES is set;
  `dotnet <cache>/refitter/2.2.0/tools/net10.0/any/refitter.dll --settings-file .refitter` works.

**A6 (2026-12-04).**
- **`var.flags_table = { storage_account_id, name }`**, not an endpoint: the role assignment needs the account's id for
  its scope (`<id>/tableServices/default/tables/<name>`), and the endpoint follows from it (public cloud). Null (the
  default) adds nothing and the API serves flags.json's defaults.
- **The API gets** `Flags__TableEndpoint`, `Flags__TableName`, `Flags__Environment` (every `j<NNN>` reads `preview`) and
  `AZURE_CLIENT_ID`, so DefaultAzureCredential uses the app's user-assigned identity.
- **The table is not created here.** It is shared by every environment; who makes it is spec 28 step 4's to settle.
- **`infra check` had two A3 gaps:** `AddAzureStorage("flagstorage")` had no row, and `AddCSharpApp("flags-register")`
  would have demanded a `containerapp.flags-register.tf`. Both are now in InfraMap and RESOURCE-MAP.md.

**A7 (2026-12-04).**
- **`docs/FLAGS.md`** ships in every scaffold (staging flattens `base-project/docs/`): adding, turning on, local Azurite,
  `flags_table`, telemetry (span events are in `traces`), removing, and what to keep when the sample goes.
- **The bare token `template`** had slipped into `flags.json` (`"owner": "template"`) and four comments; `dotnet new`
  rewrites it to the project name. Now "scaffold". No guard caught it: staging's prose guard covers `.tf` only.
- **Scaffold matrix, from a pack staged off this branch, in an isolated template hive** (`DOTNET_CLI_HOME`):
  - A: `aspire-base --dbProvider sqlite --resource Product` + `aspire-ui-react`: the key became
    `products.low-stock-filter` everywhere and no `Widget` survives; api 139, React 15 and build, AppHost compiles,
    `factory check flags --flag products.low-stock-filter` and `aspire-addon infra check` pass.
  - B: `aspire-base --dbProvider postgres` + `aspire-ui-blazor --web true --maui false`: api 140, Blazor 99,
    AppHost compiles, both checks pass. MAUI rows not run.
