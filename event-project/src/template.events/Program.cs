using System.Diagnostics;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Resources;
using Marten;
using Npgsql;
using OpenTelemetry.Trace;
using template.events.Abstractions;
using template.events.Endpoints;
using template.events.Handlers;
using template.events.Messaging;
using template.events.Projections;
using template.events.Storage;
using Wolverine;
using Wolverine.Marten;

var builder = WebApplication.CreateBuilder(args);

// Before the service defaults, whose exporters have to run after it: the CloudEvents attributes on the
// span an integration event is sent under.
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddProcessor(new CloudEventSpanProcessor()));

// Service discovery, resilience, health checks and OpenTelemetry - the same stock Aspire file
// template.api uses. It is what supplies /health, which the AppHost gates this resource on, and
// what puts the Marten and Wolverine spans under the incoming request in the dashboard's traces.
builder.AddServiceDefaults();

// Wolverine's handler and messaging spans, and the event store's database calls, so a write is one
// trace from the request through its handler to the store (specs/events-telemetry.md, E3).
// Npgsql's own source rather than Marten's: Marten's spans are its async daemon's background work.
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource("Wolverine", "Npgsql"));

// WidgetsController comes from src/shared/, but that is linked source rather than a referenced
// assembly, so it compiles into this one and AddControllers finds it by scanning the entry assembly
// as usual. No AddApplicationPart needed - which is a second, smaller benefit of linking.
builder.Services.AddControllers(options => options.Filters.Add<EntityScopeFilter>());

builder.Services.AddOpenApi();

// The one store-specific thing the shared controller needs. See IWidgetSummaries for why this seam
// exists rather than the controller taking IQuerySession directly.
builder.Services.AddScoped<IWidgetSummaries, WidgetSummaries>();

// The integration events' publisher, its transport (Events:Transport) and their handlers.
builder.Services.AddIntegrationEvents(builder.Configuration).AddIntegrationEventHandlers();
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(CloudEventDispatcher.ActivitySourceName));

// Injected rather than called statically so the handlers stay pure functions the unit tests can
// call with a fake clock.
builder.Services.AddSingleton(TimeProvider.System);

// The event store. This host is the Postgres one: Marten has no other backend, so the AppHost only
// declares it when Database:Provider is postgres. The sqlserver and sqlite branches run the Polecat
// and Fisher hosts instead, which are the same code against the same API from a different assembly.
//
// A dedicated events-pg container rather than the API's pg, so the two stores stay independent. The
// fallback in appsettings.Development.json is what lets `dotnet run` work standalone.
//
// Traced only inside a request or a message (specs/events-telemetry.md, E8). The async daemon and
// Wolverine's durability agent poll the store every second or so, and each poll would otherwise be
// a root trace in Application Insights - tens of thousands a day from an idle service.
var eventStore = new NpgsqlDataSourceBuilder(builder.Configuration.GetConnectionString("eventstore")!)
    .ConfigureTracing(tracing => tracing
        .ConfigureCommandFilter(_ => Activity.Current is not null)
        .ConfigureBatchFilter(_ => Activity.Current is not null))
    .Build();

builder.Services.AddMarten(options =>
    {
        options.Connection(eventStore);

        // Keeps the event tables out of the public schema, so an event store sharing a database
        // with anything else stays visibly separate.
        options.DatabaseSchemaName = "event_store";

        // Async, not Inline: the daemon owns its own checkpoint, so this read model can be rebuilt
        // independently and reports lag. The cost is eventual consistency on GET /widgets/{id} -
        // see WidgetSummaryProjection for the full note and the one-line switch to Inline.
        options.Projections.Add<WidgetSummaryProjection>(ProjectionLifecycle.Async);

        // Schema creation is Development-only, for the same reason template.api gates
        // InitializeDatabaseAsync: a scaffold must not deploy schema changes unreviewed. A real
        // deployment applies Marten's schema from its pipeline instead.
        if (!builder.Environment.IsDevelopment())
        {
            options.AutoCreateSchemaObjects = JasperFx.AutoCreate.None;
        }
    })
    .UseLightweightSessions()
    // Wires the Marten/Wolverine transactional outbox: outgoing messages are stored in the same
    // Postgres transaction that appends the events, so the two cannot disagree.
    .IntegrateWithWolverine()
    // HotCold: exactly one node runs the projection daemon at a time, elected through the database.
    // Correct whether the scaffold runs one instance or ten.
    .AddAsyncDaemon(DaemonMode.HotCold);

builder.UseWolverine(options =>
{
    options.ServiceName = "template.events";

    // Wraps every handler in a Marten transaction and commits it, which is why no handler in this
    // project calls SaveChangesAsync itself.
    options.Policies.AutoApplyTransactions();

    // Durable local queues on the Postgres outbox by default, Azure Service Bus when
    // Events:Transport says so. Shared by all three hosts - see ServiceBusTransport.
    options.UseConfiguredTransport(builder.Configuration);
});

var app = builder.Build();

// `-- schema` creates or updates the event store's tables, the outbox's included, and exits. Outside
// Development nothing here does that at startup, so the deploy pipeline runs it first (deploy.yml).
if (args is ["schema"])
{
    await app.SetupResources();
    return;
}

// Not gated on Development, matching template.api: the Swagger UI page below fetches this document
// from the browser, so gating it would leave the UI rendering an error everywhere else.
app.MapOpenApi();

app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "template.events v1");
    options.RoutePrefix = "api-docs";
    options.DocumentTitle = "template.events";
});

// No UseHttpsRedirection, matching template.api: the AppHost pins the http launch profile.
app.UseAuthorization();

app.MapControllers();

// Receives integration events over HTTP, under Events:Transport=http only.
app.MapCloudEvents();

// /health and /alive, used by the AppHost to gate this resource.
app.MapDefaultEndpoints();

app.Run();
