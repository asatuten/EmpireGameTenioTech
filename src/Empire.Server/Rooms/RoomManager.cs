using System.Collections.Concurrent;
using Empire.Core;
using Empire.Core.Contracts;
using Empire.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Empire.Server.Rooms;

public sealed class Room(string code, GameState state)
{
    public string Code { get; } = code;
    public GameState State { get; set; } = state;
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>Player id → their current SignalR connection id.</summary>
    public Dictionary<Guid, string> Connections { get; } = [];

    public bool Closed { get; set; }
}

/// <summary>
/// In-memory registry of rooms. Every state change goes through the engine under the room's gate, then each
/// connected player is sent their own projection. Nothing shared is ever broadcast.
/// </summary>
public sealed class RoomManager(
    GameEngine engine,
    IClock clock,
    IRandomSource random,
    IHubContext<GameHub, IGameClient> hub,
    IOptions<EmpireOptions> options,
    ILogger<RoomManager> logger)
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I or O
    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (Room Room, Guid PlayerId)> _connections = new();

    public int RoomCount => _rooms.Count;
    public bool TryGetRoom(string code, out Room room) => _rooms.TryGetValue(code, out room!);

    public async Task<HubResult> CreateRoomAsync(string connectionId, string deviceId, string displayName)
    {
        if (_rooms.Count >= options.Value.MaxRooms) return HubResult.Fail(ErrorCode.RoomFull, "The server is busy. Try again later.");
        await DetachAsync(connectionId);

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var code = new string(Enumerable.Range(0, 5).Select(_ => CodeAlphabet[random.Next(CodeAlphabet.Length)]).ToArray());
            if (_rooms.ContainsKey(code)) continue;

            var result = engine.CreateRoom(code, deviceId, displayName);
            if (!result.IsSuccess) return Fail(result.Error!);

            var room = new Room(code, result.State);
            if (!_rooms.TryAdd(code, room)) continue;

            await room.Gate.WaitAsync();
            try
            {
                Bind(room, connectionId, room.State.FindByDevice(deviceId)!.Id);
                await BroadcastAsync(room, result.Events);
            }
            finally { room.Gate.Release(); }

            logger.LogInformation("Room {Code} created", code);
            return HubResult.Success(code);
        }
        return HubResult.Fail(ErrorCode.RoomFull, "Could not allocate a room code.");
    }

    public Task<HubResult> JoinRoomAsync(string connectionId, string code, string deviceId, string displayName) =>
        AttachAsync(connectionId, code, deviceId, new JoinRoom(deviceId, displayName));

    public Task<HubResult> RejoinAsync(string connectionId, string code, string deviceId) =>
        AttachAsync(connectionId, code, deviceId, new Reconnect(deviceId));

    private async Task<HubResult> AttachAsync(string connectionId, string code, string deviceId, GameCommand command)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        if (!_rooms.TryGetValue(code, out var room)) return HubResult.Fail(ErrorCode.RoomNotFound, "That room doesn't exist (or has expired).");

        if (_connections.TryGetValue(connectionId, out var existing) && existing.Room != room) await DetachAsync(connectionId);

        await room.Gate.WaitAsync();
        try
        {
            if (room.Closed) return HubResult.Fail(ErrorCode.RoomNotFound, "That room has closed.");
            var result = engine.Execute(room.State, command);
            if (!result.IsSuccess) return Fail(result.Error!);
            room.State = result.State;

            var playerId = room.State.FindByDevice(deviceId)!.Id;
            Bind(room, connectionId, playerId);
            await BroadcastAsync(room, result.Events);
            return HubResult.Success(code);
        }
        finally { room.Gate.Release(); }
    }

    public async Task<HubResult> LeaveAsync(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var binding)) return HubResult.Success();
        var room = binding.Room;
        await room.Gate.WaitAsync();
        try
        {
            if (room.Connections.GetValueOrDefault(binding.PlayerId) == connectionId) room.Connections.Remove(binding.PlayerId);
            await ApplyAsync(room, new LeaveRoom(binding.PlayerId));
            CloseIfEmpty(room);
        }
        finally { room.Gate.Release(); }
        return HubResult.Success();
    }

    public async Task<HubResult> ExecuteAsync(string connectionId, Func<Guid, GameCommand> command)
    {
        if (!_connections.TryGetValue(connectionId, out var binding))
            return HubResult.Fail(ErrorCode.UnknownPlayer, "You are not in a room.");

        var room = binding.Room;
        await room.Gate.WaitAsync();
        try
        {
            if (room.Closed) return HubResult.Fail(ErrorCode.RoomNotFound, "That room has closed.");
            return await ApplyAsync(room, command(binding.PlayerId));
        }
        finally { room.Gate.Release(); }
    }

    public async Task OnDisconnectedAsync(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var binding)) return;
        var room = binding.Room;
        await room.Gate.WaitAsync();
        try
        {
            // A newer connection for the same player (fast reconnect) supersedes this one.
            if (room.Connections.GetValueOrDefault(binding.PlayerId) != connectionId) return;
            room.Connections.Remove(binding.PlayerId);
            await ApplyAsync(room, new Disconnect(binding.PlayerId));
        }
        finally { room.Gate.Release(); }
    }

    /// <summary>Advances every room's timers and expires idle or empty rooms. Called by <see cref="RoomTicker"/>.</summary>
    public async Task TickAllAsync()
    {
        var idleLimit = TimeSpan.FromMinutes(options.Value.RoomIdleMinutes);
        foreach (var room in _rooms.Values)
        {
            await room.Gate.WaitAsync();
            try
            {
                if (room.Closed) continue;
                if (clock.UtcNow - room.State.LastActivity >= idleLimit)
                {
                    await CloseAsync(room, "The room closed after 30 minutes of inactivity.");
                    continue;
                }
                await ApplyAsync(room, Tick.Instance);
                CloseIfEmpty(room);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Tick failed for room {Code}", room.Code);
            }
            finally { room.Gate.Release(); }
        }
    }

    // Caller must hold room.Gate.
    private async Task<HubResult> ApplyAsync(Room room, GameCommand command)
    {
        var result = engine.Execute(room.State, command);
        if (!result.IsSuccess) return Fail(result.Error!);
        if (!ReferenceEquals(result.State, room.State) || result.Events.Count > 0)
        {
            room.State = result.State;
            await BroadcastAsync(room, result.Events);
        }
        return HubResult.Success();
    }

    private async Task BroadcastAsync(Room room, IReadOnlyList<GameEvent> events)
    {
        var now = clock.UtcNow;
        var sends = room.Connections
            .Where(kv => room.State.FindPlayer(kv.Key) is not null)
            .Select(kv => hub.Clients.Client(kv.Value).Update(new GameUpdate(Projection.For(room.State, kv.Key, now), events)));
        await Task.WhenAll(sends);
    }

    private void Bind(Room room, string connectionId, Guid playerId)
    {
        if (room.Connections.TryGetValue(playerId, out var old) && old != connectionId) _connections.TryRemove(old, out _);
        room.Connections[playerId] = connectionId;
        _connections[connectionId] = (room, playerId);
    }

    private async Task DetachAsync(string connectionId)
    {
        if (_connections.ContainsKey(connectionId)) await LeaveAsync(connectionId);
    }

    private void CloseIfEmpty(Room room)
    {
        if (room.State.Players.All(p => p.HasLeft))
        {
            room.Closed = true;
            _rooms.TryRemove(room.Code, out _);
            logger.LogInformation("Room {Code} closed (empty)", room.Code);
        }
    }

    private async Task CloseAsync(Room room, string reason)
    {
        room.Closed = true;
        _rooms.TryRemove(room.Code, out _);
        foreach (var conn in room.Connections.Values)
        {
            _connections.TryRemove(conn, out _);
            await hub.Clients.Client(conn).RoomClosed(reason);
        }
        room.Connections.Clear();
        logger.LogInformation("Room {Code} closed: {Reason}", room.Code, reason);
    }

    private static HubResult Fail(CommandError e) => HubResult.Fail(e.Code, e.Message);
}

public sealed class RoomTicker(RoomManager rooms, IOptions<EmpireOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.DisableTicker) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(options.Value.TickMilliseconds));
        while (await timer.WaitForNextTickAsync(stoppingToken)) await rooms.TickAllAsync();
    }
}
