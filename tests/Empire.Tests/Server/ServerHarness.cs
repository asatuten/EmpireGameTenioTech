using System.Text.Json;
using Empire.Core;
using Empire.Core.Contracts;
using Empire.Server;
using Empire.Server.Rooms;
using Empire.Tests.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Empire.Tests.Server;

/// <summary>Runs the real server on Kestrel (loopback, random port) with a fake clock and manual ticks.</summary>
public sealed class ServerHarness : IAsyncDisposable
{
    private readonly List<TestClient> _clients = [];

    public required WebApplication App { get; init; }
    public required FakeClock Clock { get; init; }
    public required string Url { get; init; }
    public RoomManager Rooms => App.Services.GetRequiredService<RoomManager>();

    public static async Task<ServerHarness> StartAsync(int seed = 7)
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var app = EmpireServer.Build([], b =>
        {
            b.WebHost.UseUrls("http://127.0.0.1:0");
            b.Logging.ClearProviders();
            b.Services.AddSingleton<IClock>(clock);
            b.Services.AddSingleton<IRandomSource>(new SeededRandom(seed));
            b.Services.Configure<EmpireOptions>(o => o.DisableTicker = true);
        });
        await app.StartAsync();
        return new ServerHarness { App = app, Clock = clock, Url = app.Urls.First() };
    }

    public async Task<TestClient> ConnectAsync(string deviceId)
    {
        var client = new TestClient(Url + HubMethods.Path, deviceId);
        await client.StartAsync();
        _clients.Add(client);
        return client;
    }

    public async Task AdvanceAsync(TimeSpan by)
    {
        Clock.Advance(by);
        await Rooms.TickAllAsync();
    }

    /// <summary>Host creates a room and <paramref name="count"/>-1 others join it.</summary>
    public async Task<(string Code, List<TestClient> Players)> CreateRoomWithAsync(int count)
    {
        var host = await ConnectAsync("device-host");
        var created = await host.InvokeAsync(HubMethods.CreateRoom, host.DeviceId, "Host");
        Assert.True(created.Ok, created.Message);
        var players = new List<TestClient> { host };
        for (var i = 1; i < count; i++)
        {
            var c = await ConnectAsync($"device-p{i}");
            var joined = await c.InvokeAsync(HubMethods.JoinRoom, created.RoomCode!, c.DeviceId, $"Player{i}");
            Assert.True(joined.Ok, joined.Message);
            players.Add(c);
        }
        foreach (var p in players) await p.WaitForAsync(v => v.Players.Count == count);
        return (created.RoomCode!, players);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var c in _clients) await c.DisposeAsync();
        await App.StopAsync();
        await App.DisposeAsync();
    }
}

public sealed class TestClient : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly Lock _gate = new();
    private readonly List<string> _raw = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HubConnection Connection { get; private set; }
    public string DeviceId { get; }
    public GameUpdate? Last { get; private set; }
    public PlayerView View => Last?.View ?? throw new InvalidOperationException("No update received yet.");
    public string? ClosedReason { get; private set; }
    public List<GameEvent> AllEvents { get; } = [];
    private readonly string _url;

    public TestClient(string url, string deviceId)
    {
        _url = url;
        DeviceId = deviceId;
        Connection = Build();
    }

    private HubConnection Build()
    {
        var conn = new HubConnectionBuilder().WithUrl(_url).Build();
        conn.On<JsonElement>(HubMethods.Update, e =>
        {
            lock (_gate)
            {
                _raw.Add(e.GetRawText());
                Last = e.Deserialize<GameUpdate>(Web)!;
                AllEvents.AddRange(Last.Events);
                Signal();
            }
        });
        conn.On<string>(HubMethods.RoomClosed, r => { lock (_gate) { ClosedReason = r; Signal(); } });
        return conn;
    }

    private void Signal()
    {
        var old = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.TrySetResult();
    }

    public IReadOnlyList<string> RawUpdates { get { lock (_gate) return [.. _raw]; } }
    public void ClearRaw() { lock (_gate) _raw.Clear(); }

    public Task StartAsync() => Connection.StartAsync();

    /// <summary>Simulates a dropped connection followed by a fresh connection from the same device.</summary>
    public async Task ReconnectAsNewConnectionAsync()
    {
        await Connection.DisposeAsync();
        Connection = Build();
        await Connection.StartAsync();
    }

    public Task<HubResult> InvokeAsync(string method, params object?[] args) => Connection.InvokeCoreAsync<HubResult>(method, args);

    public async Task<PlayerView> WaitForAsync(Func<PlayerView, bool> predicate, int timeoutMs = 5000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            Task wait;
            lock (_gate)
            {
                if (Last is not null && predicate(Last.View)) return Last.View;
                wait = _changed.Task;
            }
            try { await wait.WaitAsync(cts.Token); }
            catch (OperationCanceledException) { throw new TimeoutException($"{DeviceId}: condition not met. Last phase: {Last?.View.Phase}"); }
        }
    }

    public async Task WaitForClosedAsync(int timeoutMs = 5000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            Task wait;
            lock (_gate)
            {
                if (ClosedReason is not null) return;
                wait = _changed.Task;
            }
            await wait.WaitAsync(cts.Token);
        }
    }

    public ValueTask DisposeAsync() => Connection.DisposeAsync();
}
