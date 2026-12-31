using System.Net;
using System.Text;
using template.api.Telemetry;
using template.api.tests.Infrastructure;

namespace template.api.tests.Harness;

/// <summary>
/// A log relayed from a browser says which request and which category it belongs to in the API's words,
/// never in the caller's. These go through the real API because it is Serilog that strips one leading
/// @ or $ from an attribute's name, and its enrichers that add a value only where there is none.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class RelayedLogContextTests : IAsyncLifetime
{
    private const string TraceId = "5b8efff798038103d269b633813fc60c";
    private const string SpanId = "eee19b7ec3c1b174";
    private const string Forged = "forged-by-the-caller";

    private ObservedApi _api = null!;

    public Task InitializeAsync()
    {
        _api = new ObservedApi(withRelay: true);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Theory]
    [InlineData("trace_id")]
    [InlineData("@trace_id")]
    [InlineData("$trace_id")]
    [InlineData("span_id")]
    [InlineData("@span_id")]
    [InlineData("$span_id")]
    [InlineData("trace_flags")]
    [InlineData("@trace_flags")]
    [InlineData("$trace_flags")]
    [InlineData("parent_span_id")]
    [InlineData("@parent_span_id")]
    [InlineData("$parent_span_id")]
    public async Task ARelayedLog_KeepsItsOwnTraceContext(string forgedName)
    {
        var record = await RelayLogAsync(forgedName);

        record.ShouldSatisfyAllConditions(
            () => record.TraceId.ShouldBe(TraceId),
            () => record.Attributes["trace_id"].ShouldBe(record.TraceId),
            () => record.Attributes["parent_span_id"].ShouldBe(SpanId),
            () => record.Attributes["span_id"].ShouldBeOfType<string>().ShouldMatch("^[0-9a-f]{16}$"),
            () => record.Attributes["trace_flags"].ShouldBeOfType<string>().ShouldMatch("^[0-9a-f]{2}$"),
            () => record.Attributes.Values.ShouldNotContain(Forged));
    }

    [Theory]
    [InlineData("SourceContext")]
    [InlineData("@SourceContext")]
    [InlineData("$SourceContext")]
    public async Task ARelayedLog_StaysUnderTheBrowserCategory(string forgedName)
    {
        var record = await RelayLogAsync(forgedName);

        record.Category.ShouldBe(BrowserTelemetryRelay.LogCategory);
        record.Attributes.Values.ShouldNotContain(Forged);
    }

    [Theory]
    [InlineData("CategoryName")]
    [InlineData("@CategoryName")]
    [InlineData("$CategoryName")]
    public async Task ARelayedLog_DropsACallersCategoryName(string forgedName)
    {
        var record = await RelayLogAsync(forgedName);

        record.Attributes.ShouldNotContainKey("CategoryName");
        record.Attributes.Values.ShouldNotContain(Forged);
    }

    [Theory]
    [InlineData("RequestId", "browser.RequestId")]
    [InlineData("@RequestId", "browser.RequestId")]
    [InlineData("$RequestId", "browser.RequestId")]
    [InlineData("@$RequestId", "browser.RequestId")]
    [InlineData("RequestPath", "browser.RequestPath")]
    [InlineData("ConnectionId", "browser.ConnectionId")]
    [InlineData("ActionId", "browser.ActionId")]
    [InlineData("ActionName", "browser.ActionName")]
    [InlineData("microsoft.custom_event.name", "browser.microsoft.custom_event.name")]
    [InlineData("SomeAppField", "browser.SomeAppField")]
    [InlineData("@entity.id", "browser.entity.id")]
    public async Task ARelayedLog_KeepsAnUnknownNameUnderBrowser(string forgedName, string expectedName)
    {
        var record = await RelayLogAsync(forgedName);

        // The API's own RequestId and the like may be on the record too, so it is the value that is looked for.
        record.Attributes.Where(attribute => Equals(attribute.Value, Forged))
            .Select(attribute => attribute.Key)
            .ShouldBe([expectedName]);
    }

    private async Task<CapturedLog> RelayLogAsync(string forgedName)
    {
        var marker = Guid.NewGuid().ToString("N");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/otel/v1/logs")
        {
            Content = new StringContent($$$"""
                {"resourceLogs":[{"scopeLogs":[{"logRecords":[{"severityNumber":17,"body":{"stringValue":"Loading failed"},
                  "traceId":"{{{TraceId}}}","spanId":"{{{SpanId}}}",
                  "attributes":[{"key":"{{{forgedName}}}","value":{"stringValue":"{{{Forged}}}"}},
                    {"key":"Marker","value":{"stringValue":"{{{marker}}}"}}]}]}]}]}
                """, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Sec-Fetch-Site", "same-origin");

        var response = await _api.Client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return _api.LogWith("browser.Marker", marker);
    }
}
