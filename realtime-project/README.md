# realtime-project

The source of the `aspire-realtime` add-on: live resource updates over SignalR. The decisions are in
`specs/realtime-addon.md`.

The API files and their tests are linked into `template.api` and `template.api.tests` in this workspace, so they
build and run with the base's. The React files are not: they need `@microsoft/signalr`, which only a scaffold with the
add-on has, so prove them in one (row 11 of the matrix in `templating/README.md`).
