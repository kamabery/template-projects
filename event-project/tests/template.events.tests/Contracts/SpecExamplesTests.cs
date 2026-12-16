using System.Text.Json;
using System.Text.Json.Serialization;
using template.events.Contracts;
using template.events.tests.Infrastructure;

namespace template.events.tests.Contracts;

/// <summary>
/// Reads the example in events/asyncapi.yaml into the generated contract, refusing a missing or an
/// extra field, so the example, the schema and the code cannot describe different events.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public class SpecExamplesTests
{
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerOptions.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    [Fact]
    public void The_widget_completed_example_is_a_whole_contract()
    {
        var example = Example(CloudEventTypes.WidgetCompletedV1.Type);

        var read = JsonSerializer.Deserialize<WidgetCompletedV1>(example, Strict)!;

        read.WidgetId.ShouldNotBe(Guid.Empty);
        read.Name.ShouldNotBeNullOrEmpty();
    }

    // YAML scalars arrive as strings, which is why numbers may be read from one above.
    private static string Example(string type)
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "asyncapi.yaml"));
        dynamic spec = new YamlDotNet.Serialization.DeserializerBuilder().Build().Deserialize<object>(yaml)!;

        return JsonSerializer.Serialize(spec["components"]["messages"][type]["examples"][0]["payload"]);
    }
}
