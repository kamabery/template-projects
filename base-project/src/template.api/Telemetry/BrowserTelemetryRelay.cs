using System.Diagnostics;
using System.Text.Json;

namespace template.api.Telemetry;

/// <summary>
/// Turns a browser's OTLP/HTTP JSON into this API's own telemetry, so whatever exports the API's -
/// the Azure Monitor distro in Azure - exports the browser's with it. The connection string never
/// reaches the bundle.
/// </summary>
/// <remarks>
/// <para>
/// Spans are re-created on this API's <see cref="ActivitySource"/> (the one servicedefaults already
/// traces), keeping the browser's trace id, times, kind, status and attributes. The trace id is what
/// joins the page's span to the API request it caused and that request's database call: one
/// <c>operation_Id</c> in Application Insights. An Activity cannot be given a span id, so each gets
/// a new one; its parent is the browser span's own parent (or, for a root, the browser span itself),
/// so links inside the page are approximate and the trace is exact.
/// </para>
/// <para>
/// Log records go through <see cref="ILogger"/> under <see cref="LogCategory"/>, so they pass
/// Serilog's levels, sinks and enrichers like any other log. The browser's trace and span ids are
/// made current while each is written, which is where the log pipeline reads them from.
/// </para>
/// <para>
/// Everything relayed carries <see cref="SourceAttribute"/> = <see cref="SourceValue"/>, which is what
/// marks an <c>entity.id</c> here as the browser's claim. A caller's <c>enduser.*</c> is dropped,
/// and so are attributes named like the API's own trace context (<c>trace_id</c>, <c>span_id</c>,
/// <c>trace_flags</c>, <c>parent_span_id</c>) or log category (<c>SourceContext</c>,
/// <c>CategoryName</c>). The OTLP <c>traceId</c> and <c>spanId</c> fields are kept: they are what
/// joins the page to its requests.
/// </para>
/// <para>
/// A log's other attributes are written as <c>browser.&lt;name&gt;</c>, except the <c>entity.*</c> and
/// <c>exception.*</c> names the front ends set, so none can pass for a field of the API's own such as
/// <c>RequestId</c>. A span's attributes keep their names.
/// </para>
/// </remarks>
public sealed class BrowserTelemetryRelay(string activitySourceName, ILoggerFactory loggerFactory) : IDisposable
{
    public const string LogCategory = "Browser";
    public const string SourceAttribute = "relay.source";
    public const string SourceValue = "browser";

    /// <summary>The property a relayed log's text is kept in. The text is a value, never a message
    /// format, so braces a browser logged stay as they were.</summary>
    public const string MessageAttribute = "BrowserMessage";

    private const string OriginalFormat = "{OriginalFormat}";

    private readonly ActivitySource _source = new(activitySourceName);
    private readonly ILogger _logger = loggerFactory.CreateLogger(LogCategory);

    /// <exception cref="JsonException">An item is not OTLP. Nothing from the request was relayed.</exception>
    public void RelaySpans(JsonElement exportRequest)
    {
        var spans = OtlpJson.ReadAll(exportRequest, "resourceSpans", "scopeSpans", "spans", ReadSpan);

        var current = Activity.Current;
        try
        {
            foreach (var span in spans)
            {
                RelaySpan(span);
            }
        }
        finally
        {
            // A relayed span has a remote parent, so stopping it does not hand Current back to the
            // relay's own request.
            Activity.Current = current;
        }
    }

    /// <exception cref="JsonException">An item is not OTLP. Nothing from the request was relayed.</exception>
    public void RelayLogs(JsonElement exportRequest)
    {
        var records = OtlpJson.ReadAll(exportRequest, "resourceLogs", "scopeLogs", "logRecords", ReadLog);

        var current = Activity.Current;
        try
        {
            foreach (var record in records)
            {
                RelayLog(record);
            }
        }
        finally
        {
            Activity.Current = current;
        }
    }

    public void Dispose() => _source.Dispose();

    private void RelaySpan(BrowserSpan span)
    {
        if (span is not { TraceId: { } traceId, SpanId: { } spanId, Start: { } start })
        {
            return;
        }

        var parent = new ActivityContext(traceId, span.ParentSpanId ?? spanId, ActivityTraceFlags.Recorded, isRemote: true);

        using var activity = _source.StartActivity(span.Name ?? "browser span", span.Kind, parent, span.Attributes, startTime: start);

        if (activity is null)
        {
            return;
        }

        activity.SetTag(SourceAttribute, SourceValue);
        activity.SetStatus(span.Status, span.StatusMessage);
        activity.SetEndTime((span.End ?? start).UtcDateTime);
    }

    private void RelayLog(BrowserLog record)
    {
        if (!_logger.IsEnabled(record.Level))
        {
            return;
        }

        List<KeyValuePair<string, object?>> state =
        [
            .. record.Attributes,
            new(SourceAttribute, SourceValue),
            new(MessageAttribute, record.Message),
            new(OriginalFormat, $"{{{MessageAttribute}}}"),
        ];

        // A bare Activity, not one from a source: it is never exported, it only carries the
        // browser's ids to the log pipeline while this record is written.
        using var carrier = record.TraceId is { } traceId
            ? new Activity(LogCategory)
                .SetParentId(traceId, record.SpanId ?? default, ActivityTraceFlags.Recorded)
                .Start()
            : null;

        _logger.Log(record.Level, default, state, null, (_, _) => record.Message);
    }

    private static BrowserSpan ReadSpan(JsonElement span)
    {
        var status = OtlpJson.Property(span, "status");

        return new(
            OtlpJson.TraceId(span),
            OtlpJson.SpanId(span, "spanId"),
            OtlpJson.SpanId(span, "parentSpanId"),
            OtlpJson.String(span, "name"),
            ToKind(OtlpJson.Int64(span, "kind")),
            OtlpJson.Time(span, "startTimeUnixNano"),
            OtlpJson.Time(span, "endTimeUnixNano"),
            status is { } code ? ToStatus(OtlpJson.Int64(code, "code")) : ActivityStatusCode.Unset,
            status is { } message ? OtlpJson.String(message, "message") : null,
            ReadAttributes(span));
    }

    private static BrowserLog ReadLog(JsonElement record) => new(
        OtlpJson.TraceId(record),
        OtlpJson.SpanId(record, "spanId"),
        ToLevel(OtlpJson.Int64(record, "severityNumber")),
        OtlpJson.Value(record, "body")?.ToString() ?? string.Empty,
        [.. ReadAttributes(record).Select(attribute => KeyValuePair.Create(ToLogName(attribute.Key), attribute.Value))]);

    // What the front ends set on purpose, under the same names the API's own logs use.
    private static readonly HashSet<string> FrontEndLogNames = new(StringComparer.Ordinal)
    {
        "entity.type", "entity.id", "entity.related",
        "exception.type", "exception.message", "exception.stacktrace",
    };

    // An allow list, so a caller cannot use a name the API or the app logs under, now or later. A
    // leading @ or $ goes because Serilog gives it a meaning; "@entity.id" is not "entity.id".
    private static string ToLogName(string key) =>
        FrontEndLogNames.Contains(key) ? key : $"browser.{key.TrimStart('@', '$')}";

    private static List<KeyValuePair<string, object?>> ReadAttributes(JsonElement item) =>
        [.. OtlpJson.Attributes(item).Where(attribute => !IsTheApisToSay(attribute.Key))];

    // The log enrichers add these only when they are absent, so a caller's value would stand in for the
    // API's own. CategoryName is the name the Workbook's list of browser logs filters on.
    private static readonly HashSet<string> ApiOwnedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "trace_id", "span_id", "trace_flags", "parent_span_id", "SourceContext", "CategoryName",
    };

    // The relay is anonymous, so who the user is (enduser.*), where a record came from, and which
    // request and category it belongs to are never taken from the caller's attributes. Serilog strips
    // a leading @ or $ from a name, so those forms count too.
    private static bool IsTheApisToSay(string key)
    {
        var name = key.TrimStart('@', '$');
        return name.StartsWith("enduser.", StringComparison.OrdinalIgnoreCase)
            || name == SourceAttribute
            || ApiOwnedNames.Contains(name);
    }

    // OTLP numbers its kinds from 1 (Internal) with 0 unspecified; ActivityKind starts at Internal.
    private static ActivityKind ToKind(long kind) => kind is >= 1 and <= 5 ? (ActivityKind)(kind - 1) : ActivityKind.Internal;

    private static ActivityStatusCode ToStatus(long code) => code switch
    {
        1 => ActivityStatusCode.Ok,
        2 => ActivityStatusCode.Error,
        _ => ActivityStatusCode.Unset,
    };

    // OTLP severity numbers come in fours: 1-4 TRACE, 5-8 DEBUG, 9-12 INFO, 13-16 WARN, 17-20 ERROR,
    // 21-24 FATAL. Unspecified (0) is taken as Information.
    private static LogLevel ToLevel(long severityNumber) => severityNumber switch
    {
        >= 21 => LogLevel.Critical,
        >= 17 => LogLevel.Error,
        >= 13 => LogLevel.Warning,
        >= 9 => LogLevel.Information,
        >= 5 => LogLevel.Debug,
        >= 1 => LogLevel.Trace,
        _ => LogLevel.Information,
    };

    private sealed record BrowserSpan(
        ActivityTraceId? TraceId,
        ActivitySpanId? SpanId,
        ActivitySpanId? ParentSpanId,
        string? Name,
        ActivityKind Kind,
        DateTimeOffset? Start,
        DateTimeOffset? End,
        ActivityStatusCode Status,
        string? StatusMessage,
        List<KeyValuePair<string, object?>> Attributes);

    private sealed record BrowserLog(
        ActivityTraceId? TraceId,
        ActivitySpanId? SpanId,
        LogLevel Level,
        string Message,
        List<KeyValuePair<string, object?>> Attributes);
}
