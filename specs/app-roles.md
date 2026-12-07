# App roles, and sign-in on App Service F1

**Status:** decided 2026-12-07, building. Branch `feature/app-roles`. Coordinated by ai-factory roadmap spec 28 (step 5,
blocker 5c): flagboard needs the template's sign-in on `appservice-free` plus a `FlagAdmin` role (spec B's F14).
**Owner of the decisions:** Kurt.

## Why

Flagboard is an `appservice-free` scaffold with the auth add-on, and only an admin may toggle a flag. Two gaps:

1. The auth add-on puts `Auth__*` only into `IaC/containerapp.api.tf`. `IaC/appservice.tf` has no marker for it, so an
   F1 app starts with sign-in off and every write open.
2. The template has no roles. The API knows "signed in" or not, and the Entra app registration declares none.

The role support is generic: any scaffold declares its roles, and flagboard only declares `FlagAdmin`.

## Decisions (Kurt, 2026-12-07)

| # | Decision | Not chosen |
|---|---|---|
| R1 | **Generic app roles in the template**: roles declared per environment in Terraform, enforced by an API attribute. | `FlagAdmin` built by a flagboard job only |
| R2 | **Per-environment members, with the QA user opt-in**: `auth_app_roles = { <Role> = { description, members = [object ids], qa_user = bool } }` in each `IaC/envs/<env>.tfvars`. Previews set `qa_user = true`; prod lists a real user and leaves it false. | The QA user holding every role; members only |
| R3 | **With sign-in off, a role endpoint is open, and startup logs it**, as writes are today. | Always 403 |
| R4 | **`GET /me` is unchanged** (no roles in it, no contract or client regen). | `/me` returns roles |

## Scope

- **IaC (auth add-on).** `variable "auth_app_roles"` (default `{}`, names validated) in `auth.entra-external.tf`; one
  `app_role` per entry on `azuread_application.spa` (a stable `random_uuid` id each, `User` members, `value` = the
  name); an `azuread_app_role_assignment` per member and, with `qa_user`, for the QA user. Entra puts the assigned
  roles in the access token's `roles` claim.
- **Settings on App Service.** A `local.auth_app_settings` map (the four `Auth__*`, plus `Auth__AdminEmail` when set) in
  `auth.entra-external.tf`, merged into `appservice.tf`'s `app_settings` at a new `<<addon-api-settings>>` marker by the
  add-on's wiring. Container Apps keeps its env blocks.
- **Keycloak (local).** The `spa` client gets a client-roles mapper that writes the user's `spa` client roles into a
  top-level `roles` claim of the access token, so both providers send the same claim. The realm declares no roles; the
  wiring notes say how to add one and give it to `qa`.
- **API.** `[RequireRole("<Role>")]` on an action or controller: when `Auth:Authority` is set, a convention adds an
  `AuthorizeFilter` requiring that role (a signed-in caller without it gets 403, an anonymous one 401); when it is not,
  nothing is added and startup logs that roles are not enforced. Tests: a real signed JWT through JWT bearer (no test
  scheme), so the `roles` claim mapping is what is proven; and the open-when-off case.

## Out

- Roles in `/me`, role management UI, groups, the MAUI host.
- Containerapp env blocks moving to the shared local (surgical: they work).

## Done when

- `terraform test` covers the roles, the assignments and the F1 settings; the API suite covers `RequireRole`.
- The scaffold matrix rows that take auth stay green.
- Live (with the factory): flagboard's preview on F1 signs in, and the QA user with `qa_user = true` reaches a
  `FlagAdmin` endpoint while a user without it gets 403.
