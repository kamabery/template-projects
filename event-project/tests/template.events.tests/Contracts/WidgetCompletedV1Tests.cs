using template.events.tests.Infrastructure;
using template.events.Contracts;
using Wolverine.Util;

namespace template.events.tests.Contracts;

/// <summary>
/// Guards the wire contract rather than the code.
/// </summary>
/// <remarks>
/// A contract name must be stable and independent of the CLR assembly-qualified name, because
/// consumers resolve messages by that name. Asserting through Wolverine's own
/// <c>ToMessageTypeName</c> rather than reading the attribute is what makes this a real check: it is
/// the same call the runtime makes when it stamps an outgoing envelope.
/// </remarks>
[Trait(TestCategories.Category, TestCategories.Unit)]
public class WidgetCompletedV1Tests
{
    [Fact]
    public void Wire_name_is_the_CloudEvents_type_in_the_spec()
    {
        CloudEventTypes.WidgetCompletedV1.Type.ShouldBe("widget.completed.v1");
        typeof(WidgetCompletedV1).ToMessageTypeName().ShouldBe(CloudEventTypes.WidgetCompletedV1.Type);
    }
}
