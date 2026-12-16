using System.Text.Json;
using CloudNative.CloudEvents;
using CloudNative.CloudEvents.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using template.events.Messaging;

namespace template.events.Endpoints;

/// <summary>
/// The consumer half of <c>Events:Transport=http</c>: one endpoint that takes any event the spec
/// declares, in either CloudEvents content mode, and hands it to its handler.
/// </summary>
/// <remarks>
/// Mapped only under that transport. It has no sign-in of its own, which is safe while the service's
/// ingress is internal; give it one before a webhook publisher outside can reach it.
/// </remarks>
public static class CloudEventsEndpoint
{
    public const string Path = "/integration-events";

    public static void MapCloudEvents(this IEndpointRouteBuilder app)
    {
        var transport = app.ServiceProvider.GetRequiredService<IConfiguration>()["Events:Transport"];
        if (!"http".Equals(transport, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        app.MapPost(Path, ReceiveAsync).ExcludeFromDescription();
        app.MapMethods(Path, [HttpMethods.Options], AllowOrigin).ExcludeFromDescription();
    }

    private static async Task<IResult> ReceiveAsync(HttpRequest request, CloudEventDispatcher dispatcher, CancellationToken cancellationToken)
    {
        CloudEvent cloudEvent;
        try
        {
            cloudEvent = await request.ToCloudEventAsync(CloudEventFactory.Formatter);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return Results.Problem("The request is not a CloudEvent.", statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            await dispatcher.DispatchAsync(cloudEvent, cancellationToken);
            return Results.NoContent();
        }
        catch (InvalidCloudEventException e)
        {
            return Results.Problem(e.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    // The CloudEvents webhook validation handshake: a publisher asks before it sends, and is told yes.
    private static IResult AllowOrigin(HttpRequest request, HttpResponse response)
    {
        if (request.Headers["WebHook-Request-Origin"].ToString() is not { Length: > 0 } origin)
        {
            return Results.BadRequest();
        }

        response.Headers["WebHook-Allowed-Origin"] = origin;
        response.Headers["WebHook-Allowed-Rate"] = "*";
        return Results.Ok();
    }
}
