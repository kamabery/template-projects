using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Trace;
using template.events.Handlers;
using template.events.Messaging;

var builder = FunctionsApplication.CreateBuilder(args);

// The same service defaults as every other service: OpenTelemetry and Serilog, with the OTLP sink
// pointed at the dashboard whenever the AppHost supplies an endpoint. Once deployed there is no such
// endpoint, so worker logs go to the console sink, and the Functions host records each invocation -
// success, failure, duration - in Application Insights on its own.
builder.AddServiceDefaults();

// The dispatcher that reads events, and the handlers it picks by type - the same ones the events
// service runs under the local transport. The publisher comes with them, for a handler that answers
// one event with the next; it uses the transport Events:Transport names.
builder.Services.AddIntegrationEvents(builder.Configuration).AddIntegrationEventHandlers();
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(CloudEventDispatcher.ActivitySourceName));

builder.Build().Run();
