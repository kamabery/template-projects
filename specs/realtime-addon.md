# aspire-realtime: live resource updates over SignalR, as an opt-in add-on

**Status:** grilled 2026-12-30, built on `feat/aspire-realtime`. Follows the `repl-web-socket` evaluation (2026-12-29),
which compared WebSockets.Otp with SignalR and recommended SignalR as the real-time default.
**Owner of the decisions:** Kurt.

## Decisions (Kurt, 2026-12-30)

| # | Decision |
|---|---|
| R1 | **SignalR, not WebSockets.Otp.** WebSockets.Otp stays a documented alternative and is not shipped. |
| R2 | **An opt-in add-on**, `aspire-addon add realtime`. A scaffold without it carries only two insert markers in `Program.cs` and three in the list page. |
| R3 | **The use case is live resource updates**: a change made in one browser shows in every other open list. |
| R4 | **The add-on brings the one write** that triggers it, `PUT /Widgets/{id}/quantity`. The base has none and stays that way. It is left out of the OpenAPI document, as the events add-on's routes are. |
| R5 | **A message is the id and the kind of change, never the resource.** Clients refetch, so the API stays the only data contract. They also refetch on reconnect. |
| R6 | **Best effort.** A failed send is logged and the write still succeeds. No outbox. |
| R7 | **The hub is open, as reads are**, and has no method a client can call. The write needs sign-in once auth is on. |
| R8 | **React only** in v1. Blazor follows once this is proven. |
| R9 | **Local only** in v1: the hub is mapped when `Realtime:Enabled` is true, which only the AppHost's run mode sets. A deployed API logs that it is off and the page works as before. |
| R10 | **Done** is a fresh scaffold with a renamed resource that builds, passes its tests, and carries an edit from one browser to another, including after a reconnect. |

## Why local only

Static Web Apps proxies HTTP only to a linked backend, never WebSockets, and `api_max_replicas` defaults to 3, where an
in-memory hub reaches only its own replica's clients. Azure SignalR Service answers both and is the likely next step.

## Not in this work

Azure SignalR Service and its Terraform, the Blazor hosts, and moving the controllers to Minimal APIs.
