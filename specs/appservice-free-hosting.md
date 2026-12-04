# App Service F1 hosting and a no-SQL scaffold

**Status:** grilled 2026-12-03, not built. Branch `feature/feature-flags`. Template spec B of 2 (A is
`feature-flags-openfeature.md`). Coordinated by ai-factory roadmap spec 28.
**Owner of the decisions:** Kurt.

## Why

Flagboard, the feature-flag admin app the factory will build (roadmap 28), should cost as close to nothing as
possible: an App Service **F1** (Free, Linux) web app and Table Storage. Factory jobs deploy previews through the
template's IaC, which today knows only Container Apps and a SQL database. For the factory to build flagboard and
preview it on the path it ships on, the template needs a free App Service hosting option and a scaffold that has no
SQL database.

## Decisions (Kurt, 2026-12-03)

| # | Decision | Not chosen |
|---|---|---|
| F3 | **Flagboard's home is App Service F1 (Linux) + Table Storage.** | Container Apps scale-to-zero; Static Web Apps Free + Functions |
| F5 | **The template gains an `appservice-free` hosting option**, and factory previews of a scaffold that picked it deploy through it. | Previews on ACA with a hand-deployed F1 home |
| F6 | **A scaffold can have no SQL database**: `--dbProvider none`. Its data lives in Table Storage through a `template.data` repository over `Azure.Data.Tables`, and EF Core and migrations are left out. | SQLite for metadata + Table for flags |
| F14 | **Auth stays the template's** (Entra External ID), not App Service Easy Auth. Flagboard adds a `FlagAdmin` app role. | Easy Auth on a workforce tenant |

## Step 1: the spike (before any code)

Settle these on a throwaway F1 app in the factory's subscription, record the answers here, and then destroy it:

1. **Can Linux F1 run the template's API?** F1 has no always-on, 60 CPU-minutes a day, 1 GB RAM, and possibly no custom
   containers. If containers are refused, deploy as code (`az webapp deploy` / zip of `dotnet publish`). If the API
   cannot run on F1 at all, **stop and ask Kurt**; do not fall back to ACA silently.
2. **The SPA**: served by the API (wwwroot) on the same F1 app, or a free Static Web App. Prefer the one with fewer
   resources.
3. **Limits**: how many F1 plans and apps fit per subscription and region, and whether a factory preview (`j<NNN>`) can
   add an app to one shared F1 plan or must get its own plan. This decides the preview shape.
4. **Managed identity and Key Vault references** work on F1 (expected: yes).
5. **Telemetry**: the App Insights connection and OTLP export from F1 pass `factory check telemetry` (roadmap 26/27),
   or the check needs an App Service branch (if so, record it as a roadmap 28 item).
6. **Cold start**: the first request after idle, which the deploy's smoke and the telemetry check must tolerate.

## Scope

### In

- **IaC**: an `appservice.tf` family behind a `hosting` variable (`containerapps` default, `appservice-free`): a Linux
  F1 plan (or a shared-plan lookup, per spike 3), a web app with system-assigned identity, app settings, App Insights,
  and a storage account with tables when `dbProvider = none`. `containerapp*.tf` count to zero under `appservice-free`.
  `RESOURCE-MAP.md` gets the new resources.
- **`--dbProvider none`** in `aspire-base`: no EF Core packages, no migrations projects, and no database resource in the
  AppHost (Azurite Tables instead). The Widget sample runs on a `TableWidgetRepository`. It keeps the same
  `IWidgetRepository` seam, so the API, the UI and their tests are unchanged.
- **The deploy path** the factory calls (whatever `tooling` / IaC outputs the factory reads for a preview URL) returns the
  F1 app's URL, so factory deploy step 7b and the smoke work unchanged, or the gaps are listed for roadmap 28.
- **Docs**: when to pick `appservice-free` (one small app, low traffic, cold starts OK) and its limits.

### Out

- Anything flag-specific (spec A), flagboard itself, Easy Auth, and custom domains on F1 (not supported).

## Tests (each seen red, then green)

- `terraform test`: `hosting = appservice-free` plans an F1 plan + web app + identity and no Container Apps;
  `dbProvider = none` plans tables and no database; the defaults plan exactly what they plan today (no drift).
- Scaffold matrix: a new `appservice-free` + `none` row builds and every suite passes; every existing row is unchanged.
- `TableWidgetRepository` unit tests (NSubstitute over `TableClient`), and the AppHost test with Azurite.
- Live: one scaffold applied to F1 from the factory's preview path, the smoke passes, then destroyed.

## Done when

- The spike answers are recorded above, and none of them is "stop".
- A `--dbProvider none` + `appservice-free` scaffold deploys to F1, serves its UI and API, passes the smoke, and is destroyed.
- The PR is merged in template-projects together with spec A, or after it.
