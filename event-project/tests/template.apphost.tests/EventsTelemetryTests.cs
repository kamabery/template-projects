using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static template.apphost.tests.OtelJson;

namespace template.apphost.tests;

/// <summary>
/// The events service's telemetry, read back from Aspire's dashboard (specs/events-telemetry.md):
/// a write is one trace through its Wolverine handler and the event store, the integration event's
/// consumer stays in that trace, and the store's own polling is not traced at all.
/// </summary>
/// <remarks>
/// Ships with the events slice, into the AppHost suite, and shares its AppHost: the fixture starts it
/// with Events:Enabled on. Whichever event store the scaffold has is the one under test.
/// </remarks>
[Collection(AppHostCollection.Name)]
[Trait("Category", "AppHost")]
public sealed class EventsTelemetryTests(AppHostFixture app) : IAsyncLifetime
{
    private const string EventType = "widget.completed.v1";

    // Events__Transport in the environment picks the transport for the run; "local" without it. Under
    // Service Bus the Function consumes, and otherwise the events service itself.
    private static readonly string Consumer =
        "azureservicebus".Equals(Environment.GetEnvironmentVariable("Events__Transport"), StringComparison.OrdinalIgnoreCase) ? "functions" : "events";

    private HttpClient events = null!;

    public async Task InitializeAsync()
    {
        await app.WaitAsync("events");
        await app.WaitAsync(Consumer);
        events = new HttpClient { BaseAddress = await app.OriginOfAsync("events") };
    }

    public Task DisposeAsync()
    {
        events.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_create_is_one_trace_through_its_handler_and_the_event_store()
    {
        var id = await CreateAsync();

        var trace = await app.TraceAsync("events", t => Spans(t).Any(
            s => Kind(s) == "Server" && Attribute(s, "url.path") == "/widgets" && Attribute(s, "entity.id") == id));

        var server = Spans(trace).Single(s => Kind(s) == "Server");
        Attribute(server, "entity.type").ShouldNotBeNullOrEmpty();
        Spans(trace).ShouldContain(s => Name(s).EndsWith("CreateWidget"), "The create must run its Wolverine handler under the request.");
        Spans(trace).ShouldContain(s => IsDatabase(s), "The create must carry the event store's database span.");
    }

    /// <summary>
    /// Through the API, the events service, the outbox and the transport to the consumer: one trace, and
    /// one event named the same at both ends. Wherever the transport puts the consumer, this is the test.
    /// </summary>
    [Fact]
    public async Task A_complete_through_the_API_and_its_consumer_are_one_trace()
    {
        var created = await app.Api.PostAsJsonAsync("/events/widgets", new { name = "Traced", quantity = 3 });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("widgetId").GetString()!;
        var path = $"/events/widgets/{id}/complete";
        (await app.Api.PostAsync(path, null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);

        // The consumer runs after the response, so wait for its span to join the trace.
        var trace = await app.TraceAsync("api", t => Spans(t).Any(s => Attribute(s, "url.path") == path) && Spans(t).Any(IsConsumer));

        Spans(trace).ShouldContain(s => Kind(s) == "Server" && Attribute(s, "url.path") == $"/widgets/{id}/complete" && Attribute(s, "entity.id") == id,
            "The forwarded request must be the events service's, in the same trace.");
        Spans(trace).ShouldContain(s => IsDatabase(s), "The complete must carry the event store's database span.");

        var consumer = Spans(trace).First(IsConsumer);
        var producer = Spans(trace).FirstOrDefault(s => Kind(s) == "Producer" && Attribute(s, "cloudevents.event_type") == EventType);
        producer.ValueKind.ShouldNotBe(JsonValueKind.Undefined, "The trace has no producer span naming the event.");
        Attribute(consumer, "cloudevents.event_id").ShouldBe(Attribute(producer, "cloudevents.event_id"));
        Attribute(consumer, "cloudevents.event_source").ShouldBe(Attribute(producer, "cloudevents.event_source"));

        var traceId = trace.GetProperty("traceId").GetString()!;
        var logs = await app.Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "logs", Consumer, "--trace-id", traceId);
        logs.EnumerateArray().ShouldContain(
            l => l.GetProperty("message").GetString()!.StartsWith($"Integration event {EventType} received")
                 && Attribute(l, "entity.id") == id,
            $"Trace {traceId} has no consumer log carrying entity.id.");
    }

    [Fact]
    public async Task The_event_stores_own_polling_is_not_traced()
    {
        // The projection daemon and Wolverine's durability agent poll the store every second or so.
        // Traced, each poll would be a root trace in Application Insights: tens of thousands a day.
        var before = await TraceIdsAsync();
        await Task.Delay(TimeSpan.FromSeconds(20));
        var traces = await app.Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "traces", "events", "-n", "500");

        var polling = traces.EnumerateArray()
            .Where(t => !before.Contains(t.GetProperty("traceId").GetString()!))
            .Where(IsPolling)
            .Select(t => t.GetRawText())
            .ToList();

        polling.Count.ShouldBe(0, $"Polling traces: {string.Join(Environment.NewLine, polling)}");
    }

    private static bool IsConsumer(JsonElement span) =>
        Kind(span) == "Consumer" && Attribute(span, "cloudevents.event_type") == EventType;

    private async Task<string> CreateAsync()
    {
        var response = await events.PostAsJsonAsync("/widgets", new { name = "Traced", quantity = 3 });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("widgetId").GetString()!;
    }

    private async Task<HashSet<string>> TraceIdsAsync()
    {
        var traces = await app.Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "traces", "events", "-n", "500");
        return traces.EnumerateArray().Select(t => t.GetProperty("traceId").GetString()!).ToHashSet();
    }

    // A trace whose root is a database call, the daemon's high-water mark check or Wolverine's health check:
    // work nobody asked for.
    private static bool IsPolling(JsonElement trace)
    {
        var title = trace.GetProperty("title").GetString()!;
        return title.Contains("highwatermark", StringComparison.OrdinalIgnoreCase)
               || title.Contains("wolverine_node", StringComparison.OrdinalIgnoreCase)
               || Spans(trace).Any(s => Name(s) == title && IsDatabase(s));
    }
}
