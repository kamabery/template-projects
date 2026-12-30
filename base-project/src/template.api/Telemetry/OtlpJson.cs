using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace template.api.Telemetry;

/// <summary>
/// Reads the parts of OTLP/HTTP JSON the relay uses. Hand-read rather than bound to DTOs: the relay
/// needs a handful of fields, and OTLP JSON writes 64-bit numbers as strings or numbers, ids as hex.
/// </summary>
/// <remarks>
/// A field that is absent or null has no value; one of the wrong shape throws. Read through
/// <see cref="ReadAll"/>, which makes every such failure a <see cref="JsonException"/>.
/// </remarks>
internal static class OtlpJson
{
    /// <summary>
    /// Reads every item two levels down: resourceSpans[].scopeSpans[].spans[] and the like. All of
    /// them are read before this returns, so one wrong shape anywhere refuses the whole request.
    /// </summary>
    /// <exception cref="JsonException">Something in it is not the shape OTLP gives it.</exception>
    public static List<T> ReadAll<T>(JsonElement root, string resources, string scopes, string items, Func<JsonElement, T> read)
    {
        try
        {
            return
            [
                .. Items(root, resources)
                    .SelectMany(resource => Items(resource, scopes))
                    .SelectMany(scope => Items(scope, items))
                    .Select(read),
            ];
        }
        catch (InvalidOperationException exception)
        {
            // What JsonElement throws for a value of another kind, and for text that is not valid
            // Unicode (a lone surrogate), in a value or in a property's name.
            throw new JsonException("Not OTLP/JSON.", exception);
        }
    }

    /// <summary>The property, or null when it is absent or JSON null. Throws when the parent is not an object.</summary>
    public static JsonElement? Property(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    public static string? String(JsonElement parent, string name) => Property(parent, name)?.GetString();

    public static long Int64(JsonElement parent, string name) => Property(parent, name) switch
    {
        null => 0,
        { ValueKind: JsonValueKind.String } text => long.TryParse(text.GetString(), CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new JsonException($"{name} is not an integer."),
        // Too large for 64 bits is not a wrong shape: a browser writes 1e21 as an intValue.
        { } value => value.TryGetInt64(out var number) ? number : 0,
    };

    public static DateTimeOffset? Time(JsonElement parent, string name)
    {
        var nanos = Int64(parent, name);
        return nanos > 0 ? DateTimeOffset.UnixEpoch.AddTicks(nanos / 100) : null;
    }

    // OTLP takes hex in either case; CreateFromString throws on uppercase.
    public static ActivityTraceId? TraceId(JsonElement parent) =>
        String(parent, "traceId") is { Length: 32 } hex && IsHex(hex) ? ActivityTraceId.CreateFromString(hex.ToLowerInvariant()) : null;

    public static ActivitySpanId? SpanId(JsonElement parent, string name) =>
        String(parent, name) is { Length: 16 } hex && IsHex(hex) ? ActivitySpanId.CreateFromString(hex.ToLowerInvariant()) : null;

    public static IEnumerable<KeyValuePair<string, object?>> Attributes(JsonElement parent)
    {
        foreach (var attribute in Items(parent, "attributes"))
        {
            var value = Value(attribute, "value");
            if (String(attribute, "key") is { } key)
            {
                yield return new(key, value);
            }
        }
    }

    /// <summary>
    /// An OTLP AnyValue. Scalars keep their type; an array or key/value list stays as its JSON text,
    /// as nested log properties do (L6). A null scalar, which is how a browser serialises NaN, is null.
    /// </summary>
    public static object? Value(JsonElement parent, string name)
    {
        if (Property(parent, name) is not { } anyValue)
        {
            return null;
        }

        foreach (var property in anyValue.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            return property.Name switch
            {
                "stringValue" => property.Value.GetString(),
                "boolValue" => property.Value.GetBoolean(),
                "intValue" => Int64(anyValue, "intValue"),
                "doubleValue" => property.Value.GetDouble(),
                _ => property.Value.GetRawText(),
            };
        }

        return null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name) =>
        Property(parent, name) is { } items ? items.EnumerateArray() : [];

    private static bool IsHex(string value) => value.All(char.IsAsciiHexDigit) && value.Any(c => c != '0');
}
