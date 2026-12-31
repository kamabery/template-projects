using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using template.api.Telemetry;
using template.api.tests.Infrastructure;

namespace template.api.tests.Harness;

/// <summary>
/// The /api/otel relay re-creates a browser's OTLP/HTTP JSON spans as the API's own Activities, so
/// the Azure Monitor distro exports them beside the request they led to, and writes its log records
/// through ILogger under the Browser category.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public sealed class BrowserTelemetryRelayTests : IDisposable
{
    private const string TraceId = "5b8efff798038103d269b633813fc60c";
    private const string ParentSpanId = "eee19b7ec3c1b173";
    private const string SpanId = "eee19b7ec3c1b174";

    // 2026-11-23T10:00:00Z and 250 ms later, in Unix nanoseconds - the form OTLP JSON carries them in.
    private const long StartNanos = 1_795_428_000_000_000_000;
    private const long EndNanos = StartNanos + 250_000_000;

    private readonly string _sourceName = $"relay-test-{Guid.NewGuid():N}";
    private readonly ConcurrentQueue<Activity> _spans = new();
    private readonly ActivityListener _listener;
    private readonly CapturingLogProcessor _logs = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly BrowserTelemetryRelay _relay;

    public BrowserTelemetryRelayTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == _sourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _spans.Enqueue,
        };
        ActivitySource.AddActivityListener(_listener);

        _loggerFactory = LoggerFactory.Create(logging => logging
            .SetMinimumLevel(LogLevel.Trace)
            .AddOpenTelemetry(otel => otel.AddProcessor(_logs)));

        _relay = new BrowserTelemetryRelay(_sourceName, _loggerFactory);
    }

    public void Dispose()
    {
        _relay.Dispose();
        _loggerFactory.Dispose();
        _listener.Dispose();
    }

    [Fact]
    public void Span_KeepsItsTraceIdTimesStatusAndAttributes()
    {
        _relay.RelaySpans(Json($$$"""
            {"resourceSpans":[{"resource":{"attributes":[]},"scopeSpans":[{"scope":{"name":"fetch"},"spans":[{
              "traceId":"{{{TraceId}}}","spanId":"{{{SpanId}}}","parentSpanId":"{{{ParentSpanId}}}",
              "name":"HTTP POST","kind":3,
              "startTimeUnixNano":"{{{StartNanos}}}","endTimeUnixNano":"{{{EndNanos}}}",
              "attributes":[
                {"key":"http.url","value":{"stringValue":"/api/widgets"}},
                {"key":"http.status_code","value":{"intValue":"500"}},
                {"key":"retry","value":{"boolValue":true}}],
              "status":{"code":2,"message":"server error"}}]}]}]}
            """));

        var span = _spans.ShouldHaveSingleItem();
        span.ShouldSatisfyAllConditions(
            () => span.TraceId.ToHexString().ShouldBe(TraceId),
            () => span.DisplayName.ShouldBe("HTTP POST"),
            () => span.Kind.ShouldBe(ActivityKind.Client),
            () => span.StartTimeUtc.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(StartNanos / 1_000_000).UtcDateTime),
            () => span.Duration.ShouldBe(TimeSpan.FromMilliseconds(250)),
            () => span.Status.ShouldBe(ActivityStatusCode.Error),
            () => span.StatusDescription.ShouldBe("server error"),
            () => span.GetTagItem("http.url").ShouldBe("/api/widgets"),
            () => span.GetTagItem("http.status_code").ShouldBe(500L),
            () => span.GetTagItem("retry").ShouldBe(true),
            () => span.GetTagItem(BrowserTelemetryRelay.SourceAttribute).ShouldBe(BrowserTelemetryRelay.SourceValue));
    }

    [Fact]
    public void Span_GetsANewSpanId_UnderItsBrowserParent()
    {
        _relay.RelaySpans(Json(Spans(("click", TraceId, SpanId, ParentSpanId))));

        var span = _spans.ShouldHaveSingleItem();
        span.SpanId.ToHexString().ShouldNotBe(SpanId);
        span.ParentSpanId.ToHexString().ShouldBe(ParentSpanId);
    }

    [Fact]
    public void RootSpan_StaysInItsTrace()
    {
        _relay.RelaySpans(Json(Spans(("documentLoad", TraceId, SpanId, ""))));

        _spans.ShouldHaveSingleItem().TraceId.ToHexString().ShouldBe(TraceId);
    }

    [Fact]
    public void Span_WithAnInvalidTraceId_IsSkipped_AndTheRestAreKept()
    {
        _relay.RelaySpans(Json(Spans(("bad", "not-hex", SpanId, ""), ("good", TraceId, SpanId, ""))));

        _spans.ShouldHaveSingleItem().DisplayName.ShouldBe("good");
    }

    [Fact]
    public void Relaying_LeavesTheCurrentActivityAlone()
    {
        using var request = new Activity("POST /otel/v1/traces").Start();

        _relay.RelaySpans(Json(Spans(("click", TraceId, SpanId, ParentSpanId))));

        Activity.Current.ShouldBeSameAs(request);
    }

    [Fact]
    public void LogRecord_IsWrittenUnderBrowser_WithItsLevelAttributesAndTraceId()
    {
        _relay.RelayLogs(Json($$$"""
            {"resourceLogs":[{"resource":{"attributes":[]},"scopeLogs":[{"scope":{"name":"browser"},"logRecords":[{
              "timeUnixNano":"{{{StartNanos}}}","severityNumber":17,"severityText":"Error",
              "body":{"stringValue":"Widget {id} failed"},
              "attributes":[{"key":"exception.type","value":{"stringValue":"TypeError"}}],
              "traceId":"{{{TraceId}}}","spanId":"{{{SpanId}}}"}]}]}]}
            """));

        var log = _logs.Records.ShouldHaveSingleItem();
        log.ShouldSatisfyAllConditions(
            () => log.Category.ShouldBe(BrowserTelemetryRelay.LogCategory),
            () => log.Level.ShouldBe(LogLevel.Error),
            () => log.TraceId.ShouldBe(TraceId),
            // Braces in a browser message are text, not a placeholder.
            () => log.Attributes[BrowserTelemetryRelay.MessageAttribute].ShouldBe("Widget {id} failed"),
            () => log.Attributes["exception.type"].ShouldBe("TypeError"),
            () => log.Attributes[BrowserTelemetryRelay.SourceAttribute].ShouldBe(BrowserTelemetryRelay.SourceValue));
    }

    [Fact]
    public void LogRecord_KeepsItsEntityAttributes()
    {
        // The front ends name an entity with the API's own keys, so the relay must pass them on as
        // they are for one query to cover the browser and the server.
        _relay.RelayLogs(Json($$$"""
            {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"severityNumber":17,"body":{"stringValue":"Loading failed"},
              "attributes":[{"key":"entity.type","value":{"stringValue":"Widget"}},{"key":"entity.id","value":{"stringValue":"42"}}],
              "traceId":"{{{TraceId}}}","spanId":"{{{SpanId}}}"}]}]}]}
            """));

        var log = _logs.Records.ShouldHaveSingleItem();
        log.Attributes["entity.type"].ShouldBe("Widget");
        log.Attributes["entity.id"].ShouldBe("42");
        log.Attributes[BrowserTelemetryRelay.SourceAttribute].ShouldBe(BrowserTelemetryRelay.SourceValue);
    }

    [Theory]
    [InlineData("entity.type")]
    [InlineData("entity.id")]
    [InlineData("entity.related")]
    [InlineData("exception.type")]
    [InlineData("exception.message")]
    [InlineData("exception.stacktrace")]
    public void LogRecord_KeepsTheFrontEndsOwnNames(string name)
    {
        _relay.RelayLogs(Json(LogWith(name)));

        var log = _logs.Records.ShouldHaveSingleItem();
        log.Attributes[name].ShouldBe("sent");
        log.Attributes.ShouldNotContainKey($"browser.{name}");
    }

    [Theory]
    [InlineData("Entity.Id")]
    [InlineData("BrowserMessage")]
    [InlineData("{OriginalFormat}")]
    public void LogRecord_KeepsAnyOtherNameUnderBrowser(string name)
    {
        _relay.RelayLogs(Json(LogWith(name)));

        _logs.Records.ShouldHaveSingleItem().Attributes
            .Where(attribute => Equals(attribute.Value, "sent"))
            .Select(attribute => attribute.Key)
            .ShouldBe([$"browser.{name}"]);
    }

    [Theory]
    [InlineData("enduser.id")]
    [InlineData("@enduser.role")]
    [InlineData("relay.source")]
    public void LogRecord_DropsWhatIsTheApisToSay(string name)
    {
        _relay.RelayLogs(Json(LogWith(name)));

        _logs.Records.ShouldHaveSingleItem().Attributes.Values.ShouldNotContain("sent");
    }

    [Theory]
    [InlineData("enduser.id")]
    [InlineData("@enduser.id")]
    [InlineData("$enduser.id")]
    [InlineData("@$enduser.id")]
    [InlineData("EndUser.Id")]
    [InlineData("enduser.role")]
    public void Span_DropsACallersEnduserAttributes(string name)
    {
        _relay.RelaySpans(Json(SpanWith($$$"""
            {"key":"{{{name}}}","value":{"stringValue":"someone-else"}},
            {"key":"entity.id","value":{"stringValue":"42"}}
            """)));

        var span = _spans.ShouldHaveSingleItem();
        span.TagObjects.Select(tag => tag.Key).ShouldBe(["entity.id", BrowserTelemetryRelay.SourceAttribute]);
        span.GetTagItem("entity.id").ShouldBe("42");
    }

    [Theory]
    [InlineData("trace_id")]
    [InlineData("Trace_Id")]
    [InlineData("span_id")]
    [InlineData("SPAN_ID")]
    [InlineData("trace_flags")]
    [InlineData("Trace_Flags")]
    [InlineData("parent_span_id")]
    [InlineData("PARENT_SPAN_ID")]
    [InlineData("SourceContext")]
    [InlineData("sourcecontext")]
    [InlineData("CategoryName")]
    [InlineData("categoryname")]
    [InlineData("@$trace_id")]
    public void Span_DropsACallersTraceContextAndCategory(string name)
    {
        _relay.RelaySpans(Json(SpanWith($$$"""
            {"key":"{{{name}}}","value":{"stringValue":"forged"}},
            {"key":"entity.id","value":{"stringValue":"42"}}
            """)));

        _spans.ShouldHaveSingleItem().TagObjects.ShouldBe(
            [new("entity.id", "42"), new(BrowserTelemetryRelay.SourceAttribute, BrowserTelemetryRelay.SourceValue)]);
    }

    [Fact]
    public void Span_CannotClaimAnotherSource()
    {
        // Twice, because SetTag replaces only the first of two tags with the same name.
        _relay.RelaySpans(Json(SpanWith("""
            {"key":"relay.source","value":{"stringValue":"api"}},
            {"key":"relay.source","value":{"stringValue":"api"}}
            """)));

        _spans.ShouldHaveSingleItem().TagObjects
            .ShouldBe([new(BrowserTelemetryRelay.SourceAttribute, BrowserTelemetryRelay.SourceValue)]);
    }

    [Fact]
    public void Span_WithUppercaseIds_StaysInItsTrace()
    {
        // OTLP/JSON ids are case-insensitive hex; .NET's are lowercase only.
        _relay.RelaySpans(Json(Spans(("click", TraceId.ToUpperInvariant(), SpanId.ToUpperInvariant(), ParentSpanId.ToUpperInvariant()))));

        var span = _spans.ShouldHaveSingleItem();
        span.TraceId.ToHexString().ShouldBe(TraceId);
        span.ParentSpanId.ToHexString().ShouldBe(ParentSpanId);
    }

    [Fact]
    public void AWrongShapedItem_RelaysNothingFromItsBatch()
    {
        const string valid = """{"severityNumber":17,"body":{"stringValue":"x"}}""";
        const string wrong = """{"severityNumber":17,"attributes":[{"key":"a","value":{"stringValue":5}}]}""";
        var validSpan = $$"""{"traceId":"{{TraceId}}","spanId":"{{SpanId}}","startTimeUnixNano":"{{StartNanos}}"}""";

        Should.Throw<JsonException>(() => _relay.RelaySpans(Json(
            $$"""{"resourceSpans":[{"scopeSpans":[{"spans":[{{validSpan}},{{wrong}}]}]}]}""")));
        Should.Throw<JsonException>(() => _relay.RelayLogs(Json(
            $$"""{"resourceLogs":[{"scopeLogs":[{"logRecords":[{{valid}},{{wrong}}]}]}]}""")));

        _spans.ShouldBeEmpty();
        _logs.Records.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("stringValue")]
    [InlineData("doubleValue")]
    public void ANullAttributeValue_IsNotRefused(string valueName)
    {
        var attributes = $$$"""{"key":"ratio","value":{"{{{valueName}}}":null}},{"key":"kept","value":{"stringValue":"yes"}}""";

        _relay.RelaySpans(Json(SpanWith(attributes)));
        _relay.RelayLogs(Json(
            """{"resourceLogs":[{"scopeLogs":[{"logRecords":[{"severityNumber":17,"attributes":[""" + attributes + "]}]}]}]}"));

        var span = _spans.ShouldHaveSingleItem();
        span.GetTagItem("ratio").ShouldBeNull();
        span.GetTagItem("kept").ShouldBe("yes");
        var log = _logs.Records.ShouldHaveSingleItem();
        log.Attributes.GetValueOrDefault("browser.ratio").ShouldBeNull();
        log.Attributes["browser.kept"].ShouldBe("yes");
    }

    [Theory]
    [InlineData(0, LogLevel.Information)]
    [InlineData(5, LogLevel.Debug)]
    [InlineData(9, LogLevel.Information)]
    [InlineData(13, LogLevel.Warning)]
    [InlineData(21, LogLevel.Critical)]
    public void LogRecord_SeverityNumber_MapsToALevel(int severityNumber, LogLevel expected)
    {
        _relay.RelayLogs(Json($$$"""
            {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"severityNumber":{{{severityNumber}}},"body":{"stringValue":"x"}}]}]}]}
            """));

        _logs.Records.ShouldHaveSingleItem().Level.ShouldBe(expected);
    }

    private static string Spans(params (string Name, string TraceId, string SpanId, string ParentSpanId)[] spans)
    {
        var items = spans.Select(s => $$"""
            {"traceId":"{{s.TraceId}}","spanId":"{{s.SpanId}}","parentSpanId":"{{s.ParentSpanId}}","name":"{{s.Name}}",
             "kind":1,"startTimeUnixNano":"{{StartNanos}}","endTimeUnixNano":"{{EndNanos}}"}
            """);

        return """{"resourceSpans":[{"scopeSpans":[{"spans":[""" + string.Join(",", items) + "]}]}]}";
    }

    private static string SpanWith(string attributes) =>
        $$"""{"resourceSpans":[{"scopeSpans":[{"spans":[{"traceId":"{{TraceId}}","spanId":"{{SpanId}}","startTimeUnixNano":"{{StartNanos}}","attributes":["""
        + attributes + "]}]}]}]}";

    private static string LogWith(string attributeName) => $$$"""
        {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"severityNumber":17,"body":{"stringValue":"Loading failed"},
          "attributes":[{"key":"{{{attributeName}}}","value":{"stringValue":"sent"}}]}]}]}]}
        """;

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
