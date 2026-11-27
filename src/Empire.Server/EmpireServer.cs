using Empire.Core;
using Empire.Core.Contracts;
using Empire.Server.Hubs;
using Empire.Server.Rooms;

namespace Empire.Server;

public sealed class EmpireOptions
{
    public int RoomIdleMinutes { get; set; } = 30;
    public int TickMilliseconds { get; set; } = 250;
    public int MaxRooms { get; set; } = 1000;

    /// <summary>Tests drive ticks manually.</summary>
    public bool DisableTicker { get; set; }
}

public static class EmpireServer
{
    /// <summary>Builds the app. <paramref name="configure"/> lets tests swap the clock, randomness or options.</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.Configure<EmpireOptions>(builder.Configuration.GetSection("Empire"));
        builder.Services.AddSingleton<IClock>(SystemClock.Instance);
        builder.Services.AddSingleton<IRandomSource>(SystemRandomSource.Instance);
        builder.Services.AddSingleton(sp => new GameEngine(sp.GetRequiredService<IClock>(), sp.GetRequiredService<IRandomSource>()));
        builder.Services.AddSingleton<RoomManager>();
        builder.Services.AddHostedService<RoomTicker>();
        builder.Services.AddSignalR(o =>
        {
            o.KeepAliveInterval = TimeSpan.FromSeconds(10);
            o.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
            o.MaximumReceiveMessageSize = 16 * 1024;
        });

        configure?.Invoke(builder);

        var app = builder.Build();
        app.UseWebSockets();
        app.MapGet("/", () => Results.Text("Empire server is running."));
        app.MapGet("/health", (RoomManager rooms) => Results.Ok(new { status = "ok", rooms = rooms.RoomCount }));
        app.MapHub<GameHub>(HubMethods.Path);
        return app;
    }
}
