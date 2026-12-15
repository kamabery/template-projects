using System.Text.Json;
using AutoFixture.Xunit2;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;
using Wolverine;

namespace template.events.tests.Messaging;

[Trait(TestCategories.Category, TestCategories.Unit)]
public class CloudEventSerializerTests
{
    [Theory, AutoData]
    public void The_body_is_a_structured_CloudEvent_with_the_contract_as_its_data(WidgetCompletedV1 sent)
    {
        var envelope = new Envelope(sent) { ParentId = "00-trace", CorrelationId = "corr" };
        var serializer = new CloudEventSerializer();

        using var body = JsonDocument.Parse(serializer.Write(envelope));
        var root = body.RootElement;

        serializer.ContentType.ShouldBe("application/cloudevents+json");
        root.GetProperty("specversion").GetString().ShouldBe("1.0");
        root.GetProperty("id").GetString().ShouldBe(envelope.Id.ToString());
        root.GetProperty("type").GetString().ShouldBe("widget.completed.v1");
        root.GetProperty("traceparent").GetString().ShouldBe("00-trace");
        root.GetProperty("correlationid").GetString().ShouldBe("corr");
        root.GetProperty("data").Deserialize<WidgetCompletedV1>(JsonSerializerOptions.Web).ShouldBe(sent);
    }

    [Theory, AutoData]
    public void Wolverines_placeholder_tenant_never_travels(WidgetCompletedV1 sent)
    {
        var envelope = new Envelope(sent) { TenantId = "*DEFAULT*" };

        using var body = JsonDocument.Parse(new CloudEventSerializer().Write(envelope));

        body.RootElement.TryGetProperty("tenantid", out _).ShouldBeFalse();
    }
}
