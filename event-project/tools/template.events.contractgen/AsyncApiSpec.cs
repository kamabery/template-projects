using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace template.events.contractgen;

/// <summary>
/// Reads the messages out of an AsyncAPI 3 document, refusing anything the contracts could not be
/// trusted to come from. Not a full AsyncAPI validator: it checks what the generator relies on.
/// </summary>
internal static partial class AsyncApiSpec
{
    private const string MessageRef = "#/components/messages/";

    public static IReadOnlyList<EventMessage> Read(string path)
    {
        var root = Parse(path);

        if (root.GetValueOrDefault("asyncapi") is not string version || !version.StartsWith("3."))
            throw new InvalidSpecException($"{Path.GetFileName(path)} is not an AsyncAPI 3 document.");

        var channels = ChannelsByMessage(root);

        return Map(Map(root, "components"), "messages")
            .Select(message => ReadMessage(path, (string)message.Key, message.Value, channels))
            .ToList();
    }

    private static EventMessage ReadMessage(
        string path, string type, object? value, IReadOnlyDictionary<string, string> channels)
    {
        if (!VersionedType().IsMatch(type))
            throw new InvalidSpecException($"Message '{type}' must end in .v<n>, in lower case: <resource>.<past-tense>.v<n>.");

        var message = value as Dictionary<object, object?>
            ?? throw new InvalidSpecException($"Message '{type}' is empty.");

        var attributes = Map(Map(message, "headers"), "properties");

        var declaredType = Constant(attributes, "type", type);
        if (declaredType != type)
            throw new InvalidSpecException($"Message '{type}' declares the CloudEvents type '{declaredType}'. They must be the same.");

        var dataSchema = Constant(attributes, "dataschema", type);
        if (!Uri.TryCreate(dataSchema, UriKind.Absolute, out _))
            throw new InvalidSpecException($"Message '{type}' has the dataschema '{dataSchema}'. CloudEvents requires an absolute URI.");

        if (!channels.TryGetValue(type, out var channel))
            throw new InvalidSpecException($"Message '{type}' is on no channel.");

        if (Map(message, "payload").GetValueOrDefault("$ref") is not string schemaRef)
            throw new InvalidSpecException($"Message '{type}' has no payload $ref to a schema file.");

        return new EventMessage(
            type, Constant(attributes, "source", type), dataSchema, channel,
            Path.GetFileName(schemaRef), ReadSchema(path, type, schemaRef));
    }

    private static JsonElement ReadSchema(string specPath, string type, string schemaRef)
    {
        var file = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(specPath))!, schemaRef);

        if (!File.Exists(file))
            throw new InvalidSpecException($"Message '{type}': the schema {schemaRef} does not exist.");

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.Clone();
        }
        catch (JsonException e)
        {
            throw new InvalidSpecException($"{Path.GetFileName(schemaRef)} is not valid JSON: {e.Message}");
        }
    }

    private static Dictionary<string, string> ChannelsByMessage(Dictionary<object, object?> root)
    {
        var channels = new Dictionary<string, string>();

        foreach (var (name, value) in Map(root, "channels"))
        {
            var channel = value as Dictionary<object, object?> ?? [];
            var address = channel.GetValueOrDefault("address") as string ?? (string)name;

            foreach (var message in Map(channel, "messages").Values.OfType<Dictionary<object, object?>>())
            {
                if (message.GetValueOrDefault("$ref") is string target && target.StartsWith(MessageRef))
                    channels[target[MessageRef.Length..]] = address;
            }
        }

        return channels;
    }

    private static Dictionary<object, object?> Parse(string path)
    {
        try
        {
            return new DeserializerBuilder().Build().Deserialize<Dictionary<object, object?>>(File.ReadAllText(path)) ?? [];
        }
        catch (YamlException e)
        {
            throw new InvalidSpecException($"{Path.GetFileName(path)} is not valid YAML: {e.Message}");
        }
    }

    private static string Constant(Dictionary<object, object?> attributes, string name, string type) =>
        Map(attributes, name).GetValueOrDefault("const") as string
        ?? throw new InvalidSpecException($"Message '{type}' has no headers.properties.{name}.const.");

    private static Dictionary<object, object?> Map(Dictionary<object, object?> parent, string key) =>
        parent.GetValueOrDefault(key) as Dictionary<object, object?> ?? [];

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)*\.v[1-9][0-9]*$")]
    private static partial Regex VersionedType();
}
