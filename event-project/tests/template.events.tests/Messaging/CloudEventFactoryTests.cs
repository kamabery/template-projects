using AutoFixture.Xunit2;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;

namespace template.events.tests.Messaging;

[Trait(TestCategories.Category, TestCategories.Unit)]
public class CloudEventFactoryTests
{
    [Theory, AutoData]
    public void An_event_carries_its_spec_attributes_and_its_own_context(WidgetCompletedV1 data, string id)
    {
        var context = new EventContext(id, FixedTimeProvider.DefaultNow, "00-trace", "state=1", "corr", "cause", "acme");

        var cloudEvent = CloudEventFactory.Create(data, context);

        cloudEvent.Id.ShouldBe(id);
        cloudEvent.Time.ShouldBe(FixedTimeProvider.DefaultNow);
        cloudEvent.Type.ShouldBe(CloudEventTypes.WidgetCompletedV1.Type);
        cloudEvent.Source!.ToString().ShouldBe(CloudEventTypes.WidgetCompletedV1.Source);
        cloudEvent.DataSchema!.ToString().ShouldBe(CloudEventTypes.WidgetCompletedV1.DataSchema);
        cloudEvent.DataContentType.ShouldBe("application/json");
        cloudEvent["traceparent"].ShouldBe("00-trace");
        cloudEvent["tracestate"].ShouldBe("state=1");
        cloudEvent["correlationid"].ShouldBe("corr");
        cloudEvent["causationid"].ShouldBe("cause");
        cloudEvent["tenantid"].ShouldBe("acme");
        cloudEvent.IsValid.ShouldBeTrue();
    }

    [Theory, AutoData]
    public void An_absent_context_value_is_left_out(WidgetCompletedV1 data, string id) =>
        CloudEventFactory.Create(data, new EventContext(id, FixedTimeProvider.DefaultNow))
            .GetPopulatedAttributes().Select(attribute => attribute.Key.Name).ShouldNotContain("tenantid");

    [Fact]
    public void A_type_the_spec_does_not_declare_cannot_be_published() =>
        Should.Throw<InvalidOperationException>(() => CloudEventFactory.Create("text", new EventContext("1", FixedTimeProvider.DefaultNow)))
            .Message.ShouldContain("events/asyncapi.yaml");
}
