using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using template.data;
using template.data.Repositories;

namespace template.api.Realtime;

/// <summary>The write behind a live update: saves the quantity, then tells every open browser to refetch.</summary>
/// <remarks>
/// Left out of the API's OpenAPI document: that is the base scaffold's contract, and this file comes with an add-on.
/// Needs a signed-in user whenever the API has sign-in on, as every write does (see AuthConfigurator). To announce
/// another write, inject the hub context there and send the same message after its save.
/// </remarks>
[ApiController]
[Route("Widgets/{id:int}/quantity")]
[EntityType(typeof(Widget))]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed partial class WidgetQuantityController(
    IRepository<Widget> widgets,
    IHubContext<WidgetUpdatesHub, IWidgetUpdatesClient> hub,
    ILogger<WidgetQuantityController> logger) : ControllerBase
{
    [HttpPut]
    public async Task<IActionResult> Put(int id, QuantityChange change, CancellationToken cancellationToken)
    {
        var widget = await widgets.GetByIdAsync(id, cancellationToken);
        if (widget is null)
        {
            LogNotFound(logger);
            return Problem(detail: $"No widget has id {id}.", statusCode: StatusCodes.Status404NotFound);
        }

        widget.Quantity = change.Quantity;
        widget.UpdatedOn = DateOnly.FromDateTime(DateTime.UtcNow);
        await widgets.UpdateAsync(widget, cancellationToken);
        LogUpdated(logger);

        // Best effort: the save is the truth and already done, so a failed send must not report it as failed. A browser
        // that misses this catches up on its next refetch.
        try
        {
            await hub.Clients.All.WidgetChanged(new WidgetChange(id, "updated"));
        }
        catch (Exception exception)
        {
            LogNotAnnounced(logger, exception);
        }

        return NoContent();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Widget not found")]
    private static partial void LogNotFound(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Widget quantity updated")]
    private static partial void LogUpdated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Widget saved, but open browsers were not told")]
    private static partial void LogNotAnnounced(ILogger logger, Exception exception);
}

public sealed record QuantityChange([Range(0, int.MaxValue)] int Quantity);
