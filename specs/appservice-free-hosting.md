# App Service F1 hosting and a no-SQL scaffold

**Status:** grilled 2026-12-03; step 1 spike done 2026-12-04 (answers below); steps 2 (`TableWidgetRepository`) 3 (`--dbProvider none`) and 4 (the API serves the UI) done 2026-12-05; step 5 (the IaC) done 2026-12-06; step 6 (deploy path, live F1 proof) done 2026-12-07. Branch `feature/appservice-free`. Template spec B of 2 (A is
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

### Spike answers (2026-12-04)

Run in the factory's subscription ("Azure subscription 1", signed in as factory-admin) in `rg-spike-f1`, then deleted
(the group and its purged Key Vault: nothing left). None of the answers is "stop".

1. **Linux F1 runs the template's API, both ways.**
   - **A custom container:** a public image served 200 on F1.
   - **As code:** `dotnet publish -r linux-x64 --self-contained false`, about 25 MB zipped to 9.8 MB, then
     `az webapp deploy --type zip` with runtime `DOTNETCORE:10.0`. The startup command is
     `mkdir -p /home/data && dotnet template.api.dll`.
   - **The template's API** answered `/alive`, `/health`, `/api/flags` and `/Widgets` on SQLite at
     `/home/data/app.db`. `/home` is the only persisted path.
   - **Production mode** returned 500 from `/Widgets` until the schema exists. That is the same as on Container Apps:
     nothing migrates at startup, and the deploy's `dotnet ef database update` does it.
   - **Peak working set** about 141 MB of the 1 GB, and about 12 CPU-seconds per 5 minutes under light reads, so
     F1's 60 CPU-minutes a day is not the limit for one small app.
   - **Code deploy is the simpler path:** no container registry, which F1's budget would otherwise pay for.
2. **The SPA: serve it from the API, on the same app.** This is a recommendation, not proven live.
   - The API serves no static files today. It needs `UseDefaultFiles`, static files over `wwwroot` and a fallback to
     `index.html`, with the React build (or Blazor's WASM output) published into `wwwroot`.
   - That gives one resource and the same origin, so no CORS.
   - The API already answers under `/api` (`/api/flags` and `/flags` both work). The deploy's
     `<react_url>/api/health` therefore holds with `react_url` = the app's URL.
   - A free Static Web App cannot link a backend (that needs Standard), so it would be cross-origin and add a
     resource.
3. **Limits.**
   - **This subscription has no F1 quota in centralus, eastus or eastus2.** Plan creation fails with "Current Limit
     (F1 App Service instances): 0", and needs a quota request.
   - **westus2 accepted two F1 plans.** One F1 plan ran two apps side by side (the container sample and the API).
   - **So `appservice-free` needs its own region default (westus2), not the template's centralus.** The scaffold
     docs should say so.
   - **Preview shape:** previews can either share one F1 plan or get one each. A shared plan shares its 60
     CPU-minutes a day; a plan each costs a plan per preview, but F1 plans are free. **Kurt chose a plan per preview (2026-12-05)**: each `j<NNN>` gets its own F1 plan and app, made and destroyed with its workspace.
4. **Managed identity and Key Vault references work on F1.**
   - The setup: a system-assigned identity with Key Vault Secrets User on an RBAC vault.
   - The reference `@Microsoft.KeyVault(VaultName=…;SecretName=…)` reported `Resolved`
     (`config/configreferences/appsettings`).
5. **Telemetry works.**
   - With `APPLICATIONINSIGHTS_CONNECTION_STRING` set, servicedefaults' Azure Monitor exporter sent requests,
     dependencies and traces.
   - The `feature_flag.evaluation` events arrived too, queried by Application Insights app id: the path
     `factory check telemetry` uses.
   - **No App Service branch is needed in the factory.** Deploy reads only IaC outputs (`api_url`,
     `react_url`/`blazor_web_url`, `application_insights_app_id`, `trace_page_path`), so an `appservice.tf` that
     emits the same outputs works unchanged.
   - **For roadmap 28 (finding 1):** App Service writes `feature_flag.result.value` as `False`/`True`, capitalized,
     where Aspire shows `false`/`true`. The SRE rule and its KQL should compare without regard to case.
   - **For roadmap 28 (finding 2):** every start logs a `GET /robots933456.txt` 404 request. That is App Service's
     warm-up probe, not an application error.
6. **Cold start.**
   - The first request after 25 idle minutes took **43 s**. A restart took 35 s to its first 200.
   - About 31 s of each start is the platform updating CA certificates before the app runs.
   - Warm requests take about 0.4 to 0.5 s.
   - **The deploy's smoke and the telemetry proof must allow 60 s or more for the first request** to an
     `appservice-free` app.

Smaller findings:
- `az monitor app-insights` needs an extension that prompts to install. Under automation, a failed prompt once wrote
  the az error text into the connection-string setting and crashed the app's start. Use ARM directly (`az rest`) or
  Terraform.
- Git Bash rewrites `/subscriptions/...` scopes: use `MSYS_NO_PATHCONV=1`.

## Scope

### In

- **IaC**: an `appservice.tf` family behind a `hosting` variable (`containerapps` default, `appservice-free`): a Linux
  F1 plan (or a shared-plan lookup, per spike 3), a web app with system-assigned identity, app settings, App Insights,
  and a storage account with tables when `dbProvider = none`. `containerapp*.tf` count to zero under `appservice-free`.
  `RESOURCE-MAP.md` gets the new resources.
- **`--dbProvider none`** in `aspire-base`: no EF Core packages, no migrations projects, and no database resource in the
  AppHost (Azurite Tables instead). The Widget sample runs on a `TableWidgetRepository`. It keeps the same
  `IRepository<Widget>` seam, so the API, the UI and their tests are unchanged.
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

## Progress

**B3 (2026-12-05): `--dbProvider none`.**
- **A `none` scaffold has no EF Core:** no DbContext, EF repository, design-time factory, migrations project or EF
  package. It carries `TableWidgetRepository`, and its Development startup creates and seeds the table.
- **Its AppHost runs Azurite tables:** `datastorage`/`appdb`, which `aspire-addon infra check` maps to `database.tf`.
- **Its API suite** runs on an in-memory repository (one per `ApiFactory`, as the SQLite connection is), so it still
  needs no Docker. Tests now seed through `IRepository<Widget>` on every provider.
- **A table read has a dependency span.** The configurator turns on the Azure SDK's sources (`Azure.Data.Tables.*`,
  `Azure.Core.Http`), as the sqlite branch turns on EF's. Each call is a Client span tagged
  `az.namespace=Microsoft.Tables`, the tag the Azure Monitor distro uses, and the AppHost test accepts it as the
  store's span for `none`.
- **Matrix, from a pack of this branch in an isolated hive:**
  - **C** (`--dbProvider none --resource Product` + React): API 155, AppHost 5/5, React 15 and build, AppHost
    compiles, `factory check flags` passes. Its API also served `/Products` from a real Azurite, and `aspire run`
    brought `api` up healthy on the emulator.
  - **A** (sqlite + Product) and **P** (postgres): unchanged at API 139 and 140.
  - **Open for B5:** `infra check` reports that a `none` scaffold's `database.tf` must use
    `./modules/database-none`. That module and its `dbProviderModule` case are the IaC step.

**B4 (2026-12-05): the API serves the built UI.**
- **`SpaHostingConfigurator`, off unless `wwwroot/index.html` exists.** Under Aspire nothing changes: Vite and the
  Blazor hosts serve the UI, and the API has no wwwroot. The deploy (B5/B6) publishes the React `dist`, or Blazor's
  published `wwwroot`, into the API's wwwroot.
- **One origin, the API under `/api` only.** The UI's client routes overlap the controllers' (`/widgets` is also
  `/Widgets`), so a GET that accepts `text/html`, outside `/api` and `/api-*` and with no file extension, is
  rewritten to `index.html` before routing. Swagger's `/api-docs` stays the API's page; a missing file is still a 404.
- **`.dat` is served** (Blazor WebAssembly's ICU data), which the default content types leave out.
- **Tests:** `SpaHostingTests` (11), each guard seen red on its own. API 171.
- **Matrix:** C API 166, AppHost 5/5, React 15 and build, `check flags` passes; A API 150. In C, the real React build
  copied into wwwroot, with the API alone on Azurite, served `/` and the deep link `/products` as the app, its hashed
  JS asset, `/api/Products` with the seed, `/api/flags` and `/api-docs`.
- **Seen once, not B4's:** row C's first AppHost run failed `A_read_logs_under_its_trace_with_the_entity_id` (spec
  PR #15's test), then passed twice. It reads the logs once after the trace arrives, so a late log batch fails it; it
  should poll as the flag export helper now does. A follow-up, not in this spec.

**B5 (2026-12-06): the IaC.**
- **`hosting`** (`containerapps` default, `appservice-free`). `appservice.tf`: a Linux F1 plan and web app per
  environment (`asp-<name>-<env>`, `app-<name>-<env>-<suffix>`), .NET 10 code stack, no always-on, HTTPS only, the
  app settings the container gets, `ConnectionStrings__appdb` as a Key Vault reference.
- **Identity: the template's user-assigned one**, with `key_vault_reference_identity_id`, not the system-assigned
  identity the spike used. It holds its roles before the app exists and is what `flags.tf` and the modules grant.
  To be proven live in B6.
- **Counted to zero under appservice-free**, each with a `moved` block so dev and staging do not drift: the
  Container Apps environment, the API and events container apps, the registry and AcrPull, both Static Web Apps and
  React's linked backend. `api_url`, `react_url` and `blazor_web_url` are the web app's address; `acr_*` and the
  deployment tokens are null. Auth redirects read the front-end URL locals.
- **`guards.tf` refuses** the events slice and sqlite under appservice-free.
- **`modules/database-none`:** an account with no shared keys, the `widgets` table (substituted with the resource),
  Storage Table Data Contributor on that table for the app identity, and the table endpoint as the appdb secret.
  `AZURE_CLIENT_ID` moved from `flags.tf` to `identity.tf`, set when the flag store or the none store needs it.
- **Templating:** the `dbProviderModule` none case, the module and its test pruned elsewhere, each front end's
  hosting test shipped with its add-on.
- **Found and fixed (spec A's):** `tests/flags.tftest.hcl` asserts on the container app's sourceName-named block, so
  it was rewritten in every scaffold and failed there. It is copyOnly now, like `platform.tftest.hcl`.
- **Tests:** workspace `terraform test` 57 (was 39), each new run seen red. Matrix, from a pack in an isolated hive:
  A (sqlite + Product + React) 43, B (postgres + Blazor web) 43, C (none + Product + React) 47, all validate and
  fmt clean. `infra check` passes on C (B3's open finding). Tooling 133.
- **Not in B5:** `deploy.yml` (zip deploy, the UI into wwwroot, null `acr_name`, a 60 s first request) and the
  App Service startup command (Oryx detects the dll; unproven) are B6. The auth add-on's `Auth__*` settings are
  wired into the container app only. The web app has none yet, and flagboard (F14) needs them.

**B6a (2026-12-07): the deploy path.**
- **`deploy.yml`** reads `hosting` from `envs/<vars>.tfvars` (unset or commented out is `containerapps`). Under
  `appservice-free` it always takes the full path, skips the images, the Blazor CORS second apply and both Static Web
  App publishes, and requires `web_app_name` instead of `acr_name`. It signs in again after the full apply, because
  the OIDC token lives five minutes. A new step publishes the API for linux-x64, builds React's `dist` or Blazor's
  `wwwroot` into the zip's `wwwroot`, runs `az webapp deploy --type zip`, and polls `/alive` for up to 2 minutes.
- **dbProvider none** skips the database firewall and the schema: the IaC makes the table.
- **IaC:** a `web_app_name` output, null on Container Apps, and targeted in the first apply so `read outputs` has it.
- **Tests:** tooling 146 (was 133, 13 new red first; `ReadOutputs` now asserts the `$required` loop), terraform 57,
  actionlint clean. Row C's zip, assembled locally by the step's own commands, holds one `runtimeconfig.json`, so
  Oryx has one dll to start. Run as Production, it served `/` and `/products` as the app, `/alive` `Healthy` and
  `/api/flags`.
- **Left for B6b:** the live F1 proof, which needs Kurt's yes.

**B6b (2026-12-07): the live F1 proof (a direct apply, Kurt's choice; the factory preview path is spec 28 step 4).**
- **Row C** (none + Product + React) applied from local state as factory-admin, `hosting = "appservice-free"`,
  westus2, `j901`. The app was deployed with the workflow step's own commands, smoked, and destroyed: 18 resources, the
  group gone, no vault left soft-deleted.
- **Proven:** the plan holds no Container Apps, registry or Static Web App. A second plan shows no changes. The
  `ConnectionStrings__appdb` Key Vault reference shows `Resolved` through the **user-assigned** identity. App Service
  started the dll with **no startup command**. `az webapp deploy` returned once the site ran, and `/alive` answered on
  the first poll. `/`, `/products` (HTML), `/api/flags`, `/api/Products` (`[]`) and `/api-docs` all answered.
  App Insights, queried by app id, held the requests, a `GET /msi/token`, and `TableClient.Query` spans
  (`Microsoft.Tables`) against the products table.
- **Found and fixed:**
  - azurerm's `azurerm_storage_account` cannot manage a keyless account. Create failed on a key-based queue read
    (403). With the storage data plane switched off, refresh failed on file-service properties (404, even over ARM).
    `modules/database-none` now uses the Azure Verified storage module (azapi, 0.11.0): account, table, and Table Data
    Contributor on the table. azapi went to `~> 2.12` (locked 2.14.0), and the lock gains `hashicorp/time`.
  - The module's test moved to `IaC/database-none.tftest.hcl`. From `tests/`, terraform init's per-run module folder
    is `test.tests\database-none.<run>`, and in a none scaffold on Windows init failed on every run.
- **Tests:** workspace terraform 56 (a clean init), matrix A 43, B 43, C 46 (fresh pack and init), tooling 146.
- **Follow-ups:**
  - `functions.tf`'s keyless account is the same azurerm resource, so it probably fails the same way on a fresh
    apply. Unverified here.
  - With the UI in wwwroot, `GET /` returns 404 unless the request accepts `text/html` (B4's rewrite). Browsers and
    the factory's Playwright smoke are fine; a non-browser probe of `/` is not.
  - Auth (`Auth__*`) is still not wired into `appservice.tf` (flagboard, F14).
