using template.events.Messaging;
using template.events.tests.Infrastructure;

namespace template.events.tests.Messaging;

[Trait(TestCategories.Category, TestCategories.Unit)]
public class EventContextTests
{
    private static readonly EventContext Incoming =
        new("in-1", DateTimeOffset.UnixEpoch, "00-trace", "state=1", "corr", "cause", "acme");

    [Fact]
    public void The_next_event_is_caused_by_this_one_and_stays_in_its_conversation()
    {
        var next = Incoming.Next("widget.completed.v1", FixedTimeProvider.DefaultNow);

        next.Time.ShouldBe(FixedTimeProvider.DefaultNow);
        next.CausationId.ShouldBe("in-1");
        next.CorrelationId.ShouldBe("corr");
        next.TenantId.ShouldBe("acme");
        next.TraceParent.ShouldBe("00-trace");
    }

    // A redelivered event publishes its next one again: the same id is what lets a consumer drop it.
    [Fact]
    public void A_redelivery_gives_the_next_event_the_same_id()
    {
        var first = Incoming.Next("widget.completed.v1", FixedTimeProvider.DefaultNow);
        var again = Incoming.Next("widget.completed.v1", FixedTimeProvider.DefaultNow.AddMinutes(1));

        again.Id.ShouldBe(first.Id);
        first.Id.ShouldNotBe(Incoming.Id);
    }

    [Fact]
    public void Another_type_or_another_incoming_event_gives_another_id()
    {
        var next = Incoming.Next("widget.completed.v1", FixedTimeProvider.DefaultNow).Id;

        Incoming.Next("other.v1", FixedTimeProvider.DefaultNow).Id.ShouldNotBe(next);
        (Incoming with { Id = "in-2" }).Next("widget.completed.v1", FixedTimeProvider.DefaultNow).Id.ShouldNotBe(next);
    }
}
