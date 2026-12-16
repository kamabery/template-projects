using System.Diagnostics;
using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using CloudNative.CloudEvents;
using Microsoft.Extensions.DependencyInjection;
using template.events.Contracts;

namespace template.events.Messaging;

/// <summary>
/// Reads a CloudEvent and hands its payload to the <see cref="ICloudEventHandler{T}"/>
/// for its type, inside a consumer span that continues the producer's trace.
/// </summary>
/// <remarks>
/// Throws <see cref="InvalidCloudEventException"/> for an event no retry can fix - an unknown type, a
/// missing attribute, a payload the contract does not match - so the host can dead-letter it at once.
/// Anything a handler throws passes through, and is worth a retry.
/// </remarks>
public sealed class CloudEventDispatcher(IServiceProvider services)
{
    public const string ActivitySourceName = "template.events.CloudEvents";

    internal static readonly ActivitySource Source = new(ActivitySourceName);

    private static readonly MethodInfo HandleMethod =
        typeof(CloudEventDispatcher).GetMethod(nameof(HandleAsync), BindingFlags.Instance | BindingFlags.NonPublic)!;

    public Task DispatchAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken) =>
        DispatchAsync(Read(body), cancellationToken);

    public async Task DispatchAsync(CloudEvent cloudEvent, CancellationToken cancellationToken)
    {
        var type = CloudEventTypes.All.FirstOrDefault(known => known.Type == cloudEvent.Type)
            ?? throw new InvalidCloudEventException($"The event type '{cloudEvent.Type}' is not one this service knows.");

        var context = new EventContext(
            cloudEvent.Id!,
            cloudEvent.Time ?? default,
            cloudEvent["traceparent"] as string,
            cloudEvent["tracestate"] as string,
            cloudEvent["correlationid"] as string,
            cloudEvent["causationid"] as string,
            cloudEvent["tenantid"] as string);

        // The event's own traceparent, not the ambient activity: the broker's receive is another trace.
        ActivityContext.TryParse(context.TraceParent, context.TraceState, isRemote: true, out var producer);
        using var span = Source.StartActivity($"{type.Type} process", ActivityKind.Consumer, producer);
        span?.SetTag("cloudevents.event_id", context.Id);
        span?.SetTag("cloudevents.event_type", type.Type);
        span?.SetTag("cloudevents.event_source", type.Source);

        await (Task)HandleMethod.MakeGenericMethod(type.ClrType)
            .Invoke(this, BindingFlags.DoNotWrapExceptions, null, [cloudEvent, context, cancellationToken], null)!;
    }

    private Task HandleAsync<T>(CloudEvent cloudEvent, EventContext context, CancellationToken cancellationToken)
    {
        T data;
        try
        {
            data = ((JsonElement)cloudEvent.Data!).Deserialize<T>(CloudEventFactory.PayloadJson)!;
        }
        catch (Exception e) when (e is JsonException or NullReferenceException or InvalidCastException)
        {
            throw new InvalidCloudEventException($"The data of '{cloudEvent.Type}' {cloudEvent.Id} does not match its contract.", e);
        }

        return services.GetRequiredService<ICloudEventHandler<T>>().HandleAsync(data, context, cancellationToken);
    }

    private static CloudEvent Read(ReadOnlyMemory<byte> body)
    {
        try
        {
            return CloudEventFactory.Formatter.DecodeStructuredModeMessage(
                body, new ContentType("application/cloudevents+json"), extensionAttributes: null);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw new InvalidCloudEventException("The message body is not a CloudEvent.", e);
        }
    }
}
