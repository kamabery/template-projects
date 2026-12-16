using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc;

namespace template.api.Controllers;

/// <summary>
/// The way in to the events service, whose own ingress is internal. Each action forwards one of its
/// routes to <c>Services:events</c> and returns what it answered.
/// </summary>
/// <remarks>
/// <para>One action per route rather than a catch-all, so the service's other endpoints stay internal.
/// Writes need a signed-in user whenever the API has sign-in on, as every write here does (see
/// <see cref="Startup.AuthConfigurator"/>).</para>
/// <para>Left out of the API's OpenAPI document: that is the base scaffold's contract, and this file
/// comes with an add-on. The events service documents these routes itself.</para>
/// </remarks>
[ApiController]
[Route("events/widgets")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class WidgetEventsController(IConfiguration configuration) : ControllerBase
{
    // Its own client, not IHttpClientFactory's: the service defaults retry every request, and a create
    // that timed out on the way back would be made twice. The trace still crosses.
    private static readonly HttpClient Events = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

    [HttpPost]
    public Task<IActionResult> Create(CancellationToken cancellationToken) => ForwardAsync("/widgets", cancellationToken);

    [HttpPost("{id:guid}/complete")]
    public Task<IActionResult> Complete(Guid id, CancellationToken cancellationToken) => ForwardAsync($"/widgets/{id}/complete", cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => ForwardAsync($"/widgets/{id}", cancellationToken);

    private async Task<IActionResult> ForwardAsync(string path, CancellationToken cancellationToken)
    {
        if (configuration["Services:events"] is not { Length: > 0 } address)
        {
            return Problem("The events service is not part of this run.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var request = new HttpRequestMessage(HttpMethod.Parse(Request.Method), new Uri(new Uri(address), path));
        if (HttpMethods.IsPost(Request.Method))
        {
            request.Content = new StreamContent(Request.Body);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(Request.ContentType, out var type) ? type : null;
        }

        try
        {
            using var response = await Events.SendAsync(request, cancellationToken);
            return new ContentResult
            {
                StatusCode = (int)response.StatusCode,
                ContentType = response.Content.Headers.ContentType?.ToString(),
                Content = await response.Content.ReadAsStringAsync(cancellationToken),
            };
        }
        catch (HttpRequestException)
        {
            return Problem("The events service did not answer.", statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
