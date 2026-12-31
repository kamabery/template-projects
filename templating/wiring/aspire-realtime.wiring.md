# Wiring: live updates over SignalR

`dotnet new` can write files but cannot merge into existing ones. These are the edits that finish the job. Apply them
exactly, then delete the `.scaffold/` directory.

---

## 1. `src/template.api/Program.cs` - the services and the hub

```csharp wire file=src/template.api/Program.cs at=<<addon-api-services>> pos=above
// Live updates over SignalR - see RealtimeConfigurator.
builder.ConfigureRealtimeBuilder();
```

```csharp wire file=src/template.api/Program.cs at=<<addon-api-endpoints>> pos=above
app.MapRealtime();
```

## 2. `.aspire/apphost.cs` - on for local runs

```csharp wire file=.aspire/apphost.cs at=<<addon-resources>> pos=below
// Live updates, for local runs only - see RealtimeConfigurator for why a deployment leaves them off.
if (builder.ExecutionContext.IsRunMode) api.WithEnvironment("Realtime__Enabled", "true");
```

## 3. React - the client package, and WebSockets through the dev proxy

```json wire file=src/ui/react/package.json at="@openfeature/react-sdk" pos=above
    "@microsoft/signalr": "^10.0.11",
```

Vite's proxy passes a WebSocket upgrade on only when told to:

```ts wire file=src/ui/react/vite.config.ts at=changeOrigin: pos=above
        ws: true,
```

## 4. `src/ui/react/src/routes/widgets.tsx` - the list listens, each card can write

```tsx wire file=src/ui/react/src/routes/widgets.tsx at=<<addon-list-imports>> pos=above
import { WidgetQuantity, useLiveWidgets } from '@/components/widgets/live-updates'
```

```tsx wire file=src/ui/react/src/routes/widgets.tsx at=<<addon-list-page>> pos=above
  useLiveWidgets()
```

```tsx wire file=src/ui/react/src/routes/widgets.tsx at=<<addon-list-card>> pos=above
      <WidgetQuantity widget={widget} />
```

---

## Verify

`npm install` is required, not optional: it puts the new package in `package-lock.json`, and the deploy workflow's
`npm ci` fails until that is committed.

```bash
cd src/ui/react && npm install && npm test && npm run build
aspire run      # open /widgets in two browsers; + or - in one changes the other
```

## Notes for the generated docs

- `PUT /Widgets/{id}/quantity` saves and then sends `WidgetChanged` (the id and `updated`) to every browser connected
  to `/hubs/widgets`. The browser refetches; the message never carries the data. The route is not in
  `contracts/api.openapi.json`.
- To announce another write, inject `IHubContext<WidgetUpdatesHub, IWidgetUpdatesClient>` and send after the save. A send
  that fails is logged and the write still succeeds.
- The hub is open, as reads are, and has no method a client can call. The write needs sign-in once auth is on.
- **Live updates are local only.** `Realtime:Enabled` is set by the AppHost and nothing else, and a deployed API logs that
  they are off. Do not just turn it on in Azure: Static Web Apps does not proxy WebSockets to a linked API, and with
  more than one replica a browser hears only about changes made on its own. Azure SignalR Service answers both.
- **The write is not local only.** `PUT /Widgets/{id}/quantity` and its two buttons ship in every deployment, and without
  sign-in anyone who can reach the API can use them. Add sign-in, or remove the write, before deploying.
- After adding this, run `npm install` in `src/ui/react` and commit `package-lock.json`.
