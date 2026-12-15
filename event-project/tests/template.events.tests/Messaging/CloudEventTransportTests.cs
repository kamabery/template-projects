using System.Text.Json;
using AutoFixture.Xunit2;
using Azure;
using Azure.Messaging.EventGrid;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using template.events.Contracts;
using template.events.Messaging;
using template.events.tests.Infrastructure;

namespace template.events.tests.Messaging;

/// <summary>What each transport puts on its broker's wire: the same structured CloudEvent.</summary>
[Trait(TestCategories.Category, TestCategories.Unit)]
public class CloudEventTransportTests
{
    private static readonly EventContext Context = new("evt-1", FixedTimeProvider.DefaultNow, "00-trace");

    [Theory, AutoData]
    public async Task Local_hands_the_event_to_its_handler_through_the_wire_format(WidgetCompletedV1 data)
    {
        var handler = new RecordingHandler();
        await using var services = new ServiceCollection()
            .AddTransient<CloudEventDispatcher>()
            .AddScoped<ICloudEventHandler<WidgetCompletedV1>>(_ => handler)
            .BuildServiceProvider(validateScopes: true);

        await new LocalCloudEventTransport(services.GetRequiredService<IServiceScopeFactory>())
            .SendAsync(CloudEventFactory.Create(data, Context), "", CancellationToken.None);

        handler.Data.ShouldBe(data);
        handler.Context!.Id.ShouldBe("evt-1");
    }

    [Theory, AutoData]
    public async Task Service_Bus_gets_a_structured_event_on_the_channels_queue(WidgetCompletedV1 data)
    {
        var client = new FakeServiceBusClient();

        await new ServiceBusCloudEventTransport(client)
            .SendAsync(CloudEventFactory.Create(data, Context), "widget-completed", CancellationToken.None);

        client.Queue.ShouldBe("widget-completed");
        var message = client.Sender.Message!;
        message.MessageId.ShouldBe("evt-1");
        message.ContentType.ShouldBe("application/cloudevents+json");
        ShouldBeTheEvent(message.Body.ToArray(), data);
    }

    [Theory, AutoData]
    public async Task Event_Grid_gets_a_batch_of_one_structured_event(WidgetCompletedV1 data)
    {
        var topic = new FakeTopic();

        await new EventGridCloudEventTransport(topic)
            .SendAsync(CloudEventFactory.Create(data, Context), "widget-completed", CancellationToken.None);

        using var batch = JsonDocument.Parse(topic.Body);
        batch.RootElement.GetArrayLength().ShouldBe(1);
        ShouldBeTheEvent(JsonSerializer.SerializeToUtf8Bytes(batch.RootElement[0]), data);
    }

    private static void ShouldBeTheEvent(byte[] body, WidgetCompletedV1 data)
    {
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("id").GetString().ShouldBe("evt-1");
        json.RootElement.GetProperty("type").GetString().ShouldBe("widget.completed.v1");
        json.RootElement.GetProperty("traceparent").GetString().ShouldBe("00-trace");
        json.RootElement.GetProperty("data").Deserialize<WidgetCompletedV1>(JsonSerializerOptions.Web).ShouldBe(data);
    }

    private sealed class FakeServiceBusClient : ServiceBusClient
    {
        public FakeSender Sender { get; } = new();
        public string? Queue { get; private set; }

        public override ServiceBusSender CreateSender(string queueOrTopicName)
        {
            Queue = queueOrTopicName;
            return Sender;
        }
    }

    private sealed class FakeSender : ServiceBusSender
    {
        public ServiceBusMessage? Message { get; private set; }

        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            Message = message;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTopic : EventGridPublisherClient
    {
        public ReadOnlyMemory<byte> Body { get; private set; }

        public override Task<Response> SendEncodedCloudEventsAsync(ReadOnlyMemory<byte> cloudEvents, CancellationToken cancellationToken = default)
        {
            Body = cloudEvents;
            return Task.FromResult<Response>(null!);
        }
    }
}
