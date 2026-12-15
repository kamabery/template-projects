using Microsoft.Extensions.DependencyInjection;
using template.events.Contracts;
using template.events.Messaging;

namespace template.events.Handlers;

/// <summary>Every integration event's handler, one per type. Add a line here with each event you consume.</summary>
public static class IntegrationEventHandlers
{
    public static IServiceCollection AddIntegrationEventHandlers(this IServiceCollection services) => services
        .AddTransient<ICloudEventHandler<WidgetCompletedV1>, WidgetCompletedV1Handler>();
}
