# Integration events: CloudEvents on the wire, AsyncAPI as the source of truth

**Status:** grilled 2026-12-03, checked against main and C8-C10 added 2026-12-15. Steps 1-3 built the same day; Both brokers proven on Azure 2026-12-16 (one-off Postgres environment, destroyed after). No PR is open. Branch `feature/29-cloudevents`. Coordinated by ai-factory roadmap spec 29,
which runs after 28. **Owner of the decisions:** Kurt.

## Why

The `aspire-events` add-on publishes one integration event, `WidgetCompletedV1`
(`event-project/src/shared/Contracts/WidgetCompletedV1.cs`, wire name `widget-completed-v1`). It goes either through a
durable local queue or through an Azure Service Bus queue to an Azure Function (`WidgetCompletedV1Function`, read
with `WidgetCompletedV1Wire`). The contract is a hand-written C# record, and its body is Wolverine's own JSON. So the
event's shape is defined by the code, and the wire format is tied to the library.

Kurt wants event-driven apps to be **as agnostic as possible to the underlying technology**, with **the specification
as the source of truth**:
- Integration events travel as [CloudEvents](https://cloudevents.io/), using the
  [C# SDK](https://github.com/cloudevents/sdk-csharp).
- Each app describes its events in an [AsyncAPI 3](https://www.asyncapi.com/docs/reference/specification/v3.0.0)
  document, and the C# contracts are generated from it.
- Moving brokers is a configuration switch. The contract and the code that uses it do not change.

## Decisions (Kurt, 2026-12-03)

| # | Decision | Not chosen |
|---|---|---|
| C1 | **`events/asyncapi.yaml` (AsyncAPI 3) is the source of truth.** It declares each integration event: its CloudEvents `type`, `source`, `dataschema` and `specversion` (`1.0`), and its channel. Payloads are JSON Schema files in `events/schemas/<type>.json`. | JSON Schema files only (no channels or bindings); markdown lines in specs |
| C2 | **Only integration events get the CloudEvents envelope.** Domain events (`WidgetCreated`, `WidgetCompleted`) stay internal, in the store and on the local queue, as in `wolverine-adoption-spec.md` §4.2. A handler maps a domain event to an integration event (§12.4, strategy 1: through the outbox). | Wrapping every event, local queue included |
| C3 | **The first new binding is HTTP + Azure Event Grid** (CloudEvents is Event Grid's native schema). Application code publishes and handles events through an app-owned seam, never through a broker SDK. | Service Bus first; no Azure |
| C4 | **CloudEvents on both brokers.** The Service Bus path and its Function stay, and their message body becomes a structured CloudEvent (AMQP binding). Event Grid is added as `Events:Transport=eventgrid`. The same `asyncapi.yaml` describes both, and a scaffold can switch between them with no code change. | Replacing Service Bus with Event Grid; Service Bus only for v1 |
| C5 | **The spec comes first, and the code is generated from it.** The contract records and a `CloudEventTypes` constants class are generated from `asyncapi.yaml` and its schemas at build time. They are never edited by hand, and a check fails when they are stale. | Hand-written records, checked against the spec |
| C7 | **Template spec first, then roadmap 29.** The factory's part (the `- Events:` grill line, `factory check events`, the SRE check) is roadmap 29 (C6). | |
| C8 | **A write reaches the events service through the API** (2026-12-15). Its ingress stays internal, and the API forwards an events route to the `Services__events` address it is already given. Sign-in applies as on any API route. | Public ingress on previews only; public ingress everywhere |
| C9 | **Event Grid delivers to the `widget-completed` Service Bus queue, and the same Function reads it** (2026-12-15). No webhook handshake, public endpoint or second deploy step. | The Function's Event Grid trigger (Terraform runs before the Function is published); a webhook into the events host |
| C10 | **One Event Grid topic per environment, previews included**, in its own resource group, as the Service Bus namespace is (2026-12-15). | A shared topic on the preview platform |

## What main changed since the grill (checked 2026-12-15)

No GitHub target or canary checked has the events slice, so there is no evidence it was ever deployed. These are fixed here, before anything new relies on a preview:

1. **The event store has no schema outside Development.** The three hosts set `AutoCreate.None`, and `deploy.yml` migrates
   `appdb` only. `deploy.yml` gets an event-store schema step beside "apply the schema".
2. **`functions.tf`'s storage account is keyless on plain azurerm**, which failed in `appservice-free-hosting.md`'s live
   proof (B6b). It moves to the Azure Verified storage module, as `modules/database-none` did.
3. **`include_events = true` is a hand edit** in the wiring files. The factory sets it (roadmap 29).
4. **App Service F1** needs nothing: `guards.tf` refuses events there.
5. **The default canary has `events: false`**, so the live proof is a one-off events preview, before the PR, on Kurt's yes.

## Scope

### In

1. **The spec files** ship with `aspire-events`:
   - `events/asyncapi.yaml` declares one message, `widget.completed.v1`. It maps the existing `widget-completed-v1`
     wire name to the CloudEvents reverse-DNS-style convention `<resource>.<past-tense>.v<n>`. Its `source` is the
     service URI (`/<app>.events`), its `dataschema` is the schema's own `$id`, `urn:schema:<app>.events:widget.completed.v1` (CloudEvents requires an absolute
     URI, so it cannot be the file's relative path), and
     `datacontenttype` is `application/json`.
   - `events/schemas/widget.completed.v1.json` (JSON Schema 2020-12) holds `widgetId`, `name` and `quantity`.
   - Channels: one Service Bus queue binding (`widget-completed`) and one Event Grid topic binding. Bindings describe
     where an event goes. They never change its shape.
   - The template symbols (`resource`, `resourceLower`) rename the type and the files like the rest of the slice.
2. **The generator.** A spike picks one of two options. If neither is clean, the build stops and asks.
   - **A source generator** reads `asyncapi.yaml` and the schemas as `AdditionalFiles`.
   - **An MSBuild target** runs a small tool before `CoreCompile` and writes the code to `obj/`.

   The generator emits `sealed record WidgetCompletedV1(...)` for each payload, and a `CloudEventTypes` class
   holding the `type`, `source` and `dataschema` constants. It replaces the hand-written `WidgetCompletedV1.cs` and
   `WidgetCompletedV1Wire`. A breaking schema change means a new `.vN` message, never an edit to an existing one;
   the factory's gate enforces this in roadmap 29.
3. **The seam** lives in `src/shared/Messaging/` and holds no broker types:
   - `IIntegrationEventPublisher.PublishAsync<T>(T data, EventContext ctx)`;
   - a `CloudEventFactory` that builds a `CloudNative.CloudEvents.CloudEvent` from a generated record and its constants;
   - `ICloudEventHandler<T>` for consumers.

   The packages, in `Directory.Packages.props` and pinned: `CloudNative.CloudEvents`,
   `CloudNative.CloudEvents.SystemTextJson`, `CloudNative.CloudEvents.AspNetCore` and `CloudNative.CloudEvents.Amqp`.
   `wolverine-adoption-spec.md` §7 still holds: the domain and application code never reference a broker SDK.
4. **The envelope mapping** turns the `wolverine-adoption-spec.md` §11.1 fields into CloudEvents attributes:

   | Wolverine spec field | CloudEvents attribute |
   |---|---|
   | `messageId` | `id` |
   | `messageType` | `type` |
   | `occurredAtUtc` | `time` |
   | `schemaVersion` | the `.vN` in `type`, plus `dataschema` |
   | `traceparent` | the `traceparent` / `tracestate` extension (distributed tracing) |
   | `correlationId`, `causationId`, `tenantId` | the `correlationid`, `causationid` and `tenantid` extensions |

   The body no longer carries `MessageId` or `SchemaVersion`.
5. **The Service Bus path (C4).** `CompleteWidgetHandler` still returns the integration event through the outbox, so
   the append and the publish still commit atomically. On the `azureservicebus` transport, the message body is a
   structured-mode CloudEvent (`application/cloudevents+json`), written either by a Wolverine envelope serializer or a
   custom message serializer (the spike picks). The Function reads it with `JsonEventFormatter`, then dispatches on
   `type` to an `ICloudEventHandler<T>`, and rejects an unknown `type` to the dead letter queue. `servicebus.tf` is
   unchanged. Its queue resource's label `order_approved` looks like a leftover; note it in the build notes and don't
   rename it here, since that would destroy and recreate the queue.
6. **The Event Grid path (C3).** `Events:Transport=eventgrid` publishes with `Azure.Messaging.EventGrid`'s
   `EventGridPublisherClient` and `CloudEvent`, using managed identity (`DefaultAzureCredential`), from an outbox-backed
   Wolverine handler, so the publish happens only after commit. The subscription delivers to the `widget-completed`
   queue by managed identity, and the Function reads it exactly as on `azureservicebus` (C9). The spike confirms that the
   delivered body is a structured CloudEvent; if it is not, stop and ask.
   - `IaC/eventgrid.tf` (AVM): an Event Grid topic with the `CloudEventSchemaV1_0` input schema, a subscription to the
     queue, EventGrid Data Sender for the events identity, and a dead-letter destination. The preview Terraform identity
     must be allowed to grant that role, and `Microsoft.EventGrid` registered (roadmap 29, "Deploy").
   - Locally, `eventgrid` has no emulator. `Events:Transport=http` posts to a consumer endpoint in the events host with
     the CloudEvents HTTP binding, so the HTTP path is tested with no Azure. That endpoint answers the CloudEvents webhook
     validation handshake (`OPTIONS`, `WebHook-Allowed-Origin`), for a webhook publisher later.
   - **The API's forwarder (C8)** ships with the events add-on: an API route passes the request to `Services__events`,
     and the trace continues through it.
7. **The trace.** On every transport the hop stays in one trace, extending events-telemetry E2 past the local queue:
   the producer writes `traceparent` into the event, and the consumer continues it. Producer and consumer spans carry
   `cloudevents.event_id`, `cloudevents.event_type` and `cloudevents.event_source` (OTel semantic conventions).
8. **Docs.** `event-project/README.md` gets a section, "Adding an integration event": edit `asyncapi.yaml` and add a
   schema, build, then handle. The agent guidance in `CLAUDE.md` gets one line: integration events start in
   `events/asyncapi.yaml`, and the generated contracts are never edited by hand.

### Out

- Kafka, RabbitMQ, SQS and EventBridge bindings (follow-ups; the seam is shaped so each is one transport class plus one binding).
- A schema registry, an AsyncAPI docs page, and binary mode on Service Bus (structured mode only in v1).
- Domain events as CloudEvents (C2).
- The factory's `- Events:` line, `factory check events` and the SRE check (roadmap 29).

## Tests (each seen red, then green)

- **Unit** (`template.events.tests`, NSubstitute + AutoFixture):
  - every schema validates its example in `asyncapi.yaml`;
  - `CloudEventFactory` sets `id`, `type`, `source`, `time`, `dataschema` and the extensions;
  - each event round-trips in structured and binary mode;
  - the consumer's dispatcher rejects an unknown `type`, and a missing required attribute;
  - the generated code matches a regeneration (no drift).
- **Generator:** a snapshot test over a fixture `asyncapi.yaml`, with one message, a new `.v2` beside a `.v1`, and an invalid schema.
- **Transports:**
  - `ServiceBusTransportTests` extended: the body is `application/cloudevents+json`;
  - the Function reads a CloudEvent from the emulator;
  - the `http` transport posts to the in-process consumer, and the webhook validation handshake answers correctly.
- **AppHost** (the `aspire-telemetry-test` fixture, `Events__Enabled=true`): on `http` and on `azureservicebus`
  (the emulator), the complete request and the consumer span are one trace, and the consumer span carries `cloudevents.event_type`.
- **`terraform test`:** `eventgrid.tf` creates a topic with the CloudEvents input schema, one subscription to the queue, the
  Data Sender assignment and the dead-letter destination; the Functions storage account is keyless on the AVM module; `servicebus.tf`'s plan is unchanged.
- **The scaffold matrix** (`templating/README.md`): every store (marten, polecat, fisher) × the `local`, `http` and
  `azureservicebus` transports builds and passes.

## Done when

- A fresh `aspire-addon add events` scaffold has `events/asyncapi.yaml`, builds its contracts from it, and publishes
  `widget.completed.v1` as a CloudEvent on `http` and on `azureservicebus` with no code change between them.
- Adding a `.v2` message to `asyncapi.yaml` and building produces the new record, and the hand-written code touches only the handler.
- A deployed preview with `Events:Transport=eventgrid` delivers the event through Event Grid, in one trace that shows
  in Application Insights. The live check is a one-off events preview, on Kurt's yes; the write goes through the API.
- Every suite is green and the PR is merged in template-projects.

## Build notes

**Spikes (2026-12-15).**
- **Generator: the MSBuild tool.** A source generator read the YAML only with a packaging workaround for YamlDotNet, and
  then other source generators could not see the records it emitted: `[JsonSerializable(typeof(WidgetCompletedV1))]` failed
  to build (SYSLIB1030, CS1061). The tool runs before compile, writes to `obj/`, reruns only when the spec, a schema or the
  tool changes, and adds nothing to the published output. The contracts are generated by the build and never committed, so they cannot be stale.
- **Wolverine: a custom `IMessageSerializer` on the queue's endpoint** (`DefaultSerializer(...)`), writing with the SDK's
  `JsonEventFormatter`. Wolverine 6.33's own `InteropWithCloudEvents` has no `dataschema`, writes null `topic`, `tenantid`
  and `tracestate`, and its envelope type is internal. The custom one kept the request's trace in `traceparent` and round-tripped
  through the SDK. It ran over Wolverine's TCP transport; Service Bus is proven by the emulator tests.

**Step 1, the spec files and the generator (2026-12-15).** `events/asyncapi.yaml` and its schema replace the hand-written
contract; `tools/template.events.contractgen` generates it, through `src/shared/Contracts/Contracts.targets`.
- Under `tools/`, not `src/`: `deploy.yml` takes the first `src/*.events*` project as the events host.
- **Tests:** events 27 (14 generator tests red first), tooling 148. Fresh scaffolds on Postgres, SQL Server and SQLite build and
  pass their events suites; the Postgres image and the Function's publish build.
- **Live trace tests:** 3/3 in the Postgres scaffold with `Flags__Store=manifest`, changed in that throwaway copy only. In this
  workspace the AppHost suite did not run: `flags-register` finishes, but Aspire keeps reporting it as Running, so `api`
  waits for it (seen once here, and in the feature-flags build; two earlier runs also got no result, cause not seen). Not fixed here.

**Step 2, CloudEvents on Service Bus (2026-12-15).** The seam in `src/shared/Messaging/`: `CloudEventFactory`,
`CloudEventSerializer` (publishing hosts), `CloudEventDispatcher` and `ICloudEventHandler<T>` (the Function).
- Every event in the spec is routed to its own channel's queue, so a new event needs no transport code.
- An event that can never be read is dead-lettered at once with its reason. A handler's failure is still retried.
- **Emulator connection fixed:** Wolverine's emulator mode assumes ports 5672 and 5300, and on random ports the events service
  could not start. It now uses the AppHost's connection string and provisions nothing there; the port is no longer pinned.
- **Tests:** events 39, red first; tooling 148.
- **Live on the emulator** (Postgres scaffold): one trace from `POST /products/{id}/complete`, through the event store and
  the `send` span, to the Function's `product.completed.v1 process` span, whose event id is the sent message's id.
- **Finished with step 3:** the producer span carries the `cloudevents.*` attributes (`CloudEventSpanProcessor`). The emulator
  used to exit on a cold start because it signed in before its SQL Server had finished recovering; the AppHost now holds it
  until the log says "Recovery is complete". Reproduced with that SQL Server held to 0.12 CPU: without the wait the emulator
  exits 139, with it the resource is healthy.

**Step 3, the other transports and Azure (2026-12-15).**
- `IIntegrationEventPublisher` and `ICloudEventTransport` (`local`, `http`, `azureservicebus`, `eventgrid`), in the hosts and the
  Function. `IntegrationEventForwarder` takes an event from the outbox to it. The hosts keep Wolverine's own Service Bus sender.
- `http`: the events service's `/integration-events`, which also answers the CloudEvents webhook handshake.
- The API forwards `events/widgets` to the events service (C8).
- `IaC/eventgrid.tf`, on the Azure Verified Module: the topic, its subscription to the queue, and dead-lettering. Not made unless
  `events_transport = "eventgrid"`. `functions.tf`'s storage account is that module family's too.
- **The event store's schema:** the hosts make no tables outside Development, so on an empty store a deployed host stopped at
  startup (`relation "event_store.wolverine_nodes" does not exist`). Each host now has a `schema` command and `deploy.yml` runs
  it. Proven on all three stores: empty database, `schema`, then the host as Production creates, completes and reads. Fisher is not
  one of JasperFx's resources and Polecat makes a document's table on first read, so those two hosts do one thing more.
- **`stage.ps1`'s resource-token guard never worked:** its pattern held two backspace characters where `\b` was meant. Fixed; it
  then refused `platform.events.tftest.hcl`, which had shipped an unrenamed event type to every scaffold.
- **Wolverine's health check was traced.** `The_event_stores_own_polling_is_not_traced` failed now and then on SQL Server. The
  cause: Wolverine traces its node health check by default (`wolverine_node_assignments`), a root trace every few seconds on every
  store. The test only noticed when the database call was exported before its parent. Turned off for all hosts; the test now looks for the check by name.
- **Proven on Azure, 2026-12-16** (a Postgres scaffold applied by hand, so deploy.yml itself was not run). Event Grid's message
  to Service Bus is the whole structured CloudEvent: content type `application/cloudevents+json; charset=utf-8`, `traceparent`
  and `correlationid` intact, peeked off the queue before the Function was deployed. On Event Grid and on Service Bus, one
  trace in Application Insights runs from the API's request to the Function's handler. The hosts' `schema` command made the
  event store's tables on Azure Postgres.
- **Found there, and older than this spec:** the deployed Function never listened to its queue. azurerm adds an
  `AzureWebJobsStorage` setting with an account key, the host prefers it to the identity settings, and the keyless account
  answers 403. `IaC/functions.tf` now blanks it, which shows as a small in-place change on every plan.

## Risks

- **The generator choice.** A source generator has to parse YAML with no package dependencies that leak into the
  consuming project, while an MSBuild tool adds a build step. Spike both briefly; if neither is clean, stop and ask.
- **Wolverine's serializer seam.** Writing a structured CloudEvent body may fight Wolverine's envelope mapping. If a
  custom `IMessageSerializer` can't do it cleanly, publish integration events from an outbox-backed handler that
  calls the seam directly, and record that in the build notes.
- **Event Grid has no local emulator.** The `http` transport stands in locally, so `eventgrid` is proven only on a
  preview. That costs a canary.
- **The CloudEvents SDK release cadence.** `sdk-csharp` releases rarely. Pin the version and record it; if the AMQP package
  lags behind .NET 10, write the structured JSON body with `JsonEventFormatter` and drop `CloudNative.CloudEvents.Amqp`.
