using template.api.Realtime;

namespace template.api.Startup;

/// <summary>
/// SignalR, mapped only when <c>Realtime:Enabled</c> is true. The AppHost turns it on for local runs.
/// </summary>
/// <remarks>
/// Off in a deployment on purpose: Static Web Apps proxies HTTP but not WebSockets to a linked API, and an in-memory
/// hub reaches only the browsers connected to its own replica. Put Azure SignalR Service in front before turning it on.
/// </remarks>
public static partial class RealtimeConfigurator
{
    private const string EnabledKey = "Realtime:Enabled";

    // Registered either way, so a write can announce itself without asking: with no hub mapped, nobody is listening.
    public static IHostApplicationBuilder ConfigureRealtimeBuilder(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSignalR();
        return builder;
    }

    public static WebApplication MapRealtime(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>(EnabledKey)) app.MapHub<WidgetUpdatesHub>("/hubs/widgets");
        else LogOff(app.Logger, EnabledKey);

        return app;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Key} is not true, so live updates are off. Pages load their data as usual.")]
    private static partial void LogOff(ILogger logger, string key);
}
