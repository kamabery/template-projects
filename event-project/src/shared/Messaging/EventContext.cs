using System.Security.Cryptography;
using System.Text;

namespace template.events.Messaging;

/// <summary>What is true of one occurrence of an event, beside its payload.</summary>
public sealed record EventContext(
    string Id,
    DateTimeOffset Time,
    string? TraceParent = null,
    string? TraceState = null,
    string? CorrelationId = null,
    string? CausationId = null,
    string? TenantId = null)
{
    /// <summary>The context of the event a handler publishes in answer to this one.</summary>
    /// <remarks>
    /// Its id is derived from this event's id and the new type, so a redelivery publishes the next
    /// event under the same id and a consumer can drop the copy. A handler that publishes two events
    /// of one type in answer to one event must tell them apart itself: <c>with { Id = ... }</c>.
    /// </remarks>
    public EventContext Next(string type, DateTimeOffset time) => this with
    {
        Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{Id}\n{type}")).AsSpan(0, 16)).ToString(),
        Time = time,
        CausationId = Id,
    };
}
