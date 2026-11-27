using Empire.Core;
using Empire.Core.Contracts;
using Empire.Server.Rooms;
using Microsoft.AspNetCore.SignalR;

namespace Empire.Server.Hubs;

public interface IGameClient
{
    Task Update(GameUpdate update);
    Task RoomClosed(string reason);
}

/// <summary>Thin transport layer: every intent is validated by the engine inside <see cref="RoomManager"/>.</summary>
public sealed class GameHub(RoomManager rooms) : Hub<IGameClient>
{
    private string Conn => Context.ConnectionId;

    public Task<HubResult> CreateRoom(string deviceId, string displayName) => rooms.CreateRoomAsync(Conn, deviceId, displayName);

    public Task<HubResult> JoinRoom(string roomCode, string deviceId, string displayName) => rooms.JoinRoomAsync(Conn, roomCode, deviceId, displayName);

    public Task<HubResult> Rejoin(string roomCode, string deviceId) => rooms.RejoinAsync(Conn, roomCode, deviceId);

    public Task<HubResult> LeaveRoom() => rooms.LeaveAsync(Conn);

    public Task<HubResult> UpdateSettings(GameSettings settings) => rooms.ExecuteAsync(Conn, id => new Empire.Core.UpdateSettings(id, settings));

    public Task<HubResult> StartRound() => rooms.ExecuteAsync(Conn, id => new Empire.Core.StartRound(id));

    public Task<HubResult> SubmitName(string name) => rooms.ExecuteAsync(Conn, id => new Empire.Core.SubmitName(id, name));

    public Task<HubResult> CloseSubmissions() => rooms.ExecuteAsync(Conn, id => new Empire.Core.CloseSubmissions(id));

    public Task<HubResult> MakeGuess(Guid targetId, string guess) => rooms.ExecuteAsync(Conn, id => new Empire.Core.MakeGuess(id, targetId, guess));

    public Task<HubResult> SendChat(string text) => rooms.ExecuteAsync(Conn, id => new Empire.Core.SendChat(id, text));

    public override Task OnDisconnectedAsync(Exception? exception) => rooms.OnDisconnectedAsync(Conn);
}
