# Integration events: CloudEvents on the wire, AsyncAPI as the source of truth

**Status:** grilled 2026-12-03, not built. Branch `feature/cloudevents`. Coordinated by ai-factory roadmap spec 29,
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

## Scope

### In

1. **The spec files** ship with `aspire-events`:
   - `events/asyncapi.yaml` declares one message, `widget.completed.v1`. It maps the existing `widget-completed-v1`
     wire name to the CloudEvents reverse-DNS-style convention `<resource>.<past-tense>.v<n>`. Its `source` is the
     service URI (`/<app>/events`), its `dataschema` points to `schemas/widget.completed.v1.json`, and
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
   Wolverine handler, so the publish happens only after commit. The consumer is either an HTTP endpoint in the events
   host or the Function's Event Grid trigger; the spike picks one. An HTTP endpoint uses the CloudEvents AspNetCore
   binding and answers the CloudEvents webhook validation handshake (`OPTIONS`, `WebHook-Allowed-Origin`).
   - `IaC/eventgrid.tf` (AVM): an Event Grid topic with the `CloudEventSchemaV1_0` input schema, a subscription to the
     consumer, Data Sender for the events identity, and a dead-letter destination.
   - Locally, `eventgrid` has no emulator. `Events:Transport=http` sends to the consumer's endpoint with the
     CloudEvents HTTP binding, so the HTTP path is tested with no Azure.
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
- **`terraform test`:** `eventgrid.tf` creates a topic with the CloudEvents input schema, one subscription, the Data
  Sender assignment and the dead-letter destination; `servicebus.tf`'s plan is unchanged.
- **The scaffold matrix** (`templating/README.md`): every store (marten, polecat, fisher) × the `local`, `http` and
  `azureservicebus` transports builds and passes.

## Done when

- A fresh `aspire-addon add events` scaffold has `events/asyncapi.yaml`, builds its contracts from it, and publishes
  `widget.completed.v1` as a CloudEvent on `http` and on `azureservicebus` with no code change between them.
- Adding a `.v2` message to `asyncapi.yaml` and building produces the new record, and the hand-written code touches only the handler.
- A deployed preview with `Events:Transport=eventgrid` delivers the event through Event Grid, in one trace that shows
  in Application Insights. The live check runs through a factory canary (roadmap 29).
- Every suite is green and the PR is merged in template-projects.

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
