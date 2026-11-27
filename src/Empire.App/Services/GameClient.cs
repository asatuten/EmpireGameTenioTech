using CommunityToolkit.Mvvm.ComponentModel;
using Empire.Core;
using Empire.Core.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace Empire.App.Services;

public enum ConnectionStatus { Disconnected, Connecting, Connected, Reconnecting }

/// <summary>
/// Single SignalR connection to the game server. Reconnects forever while in a room and re-claims the seat
/// with the device id after every reconnect. All state changes are raised on the main thread.
/// </summary>
public sealed partial class GameClient(AppSettings settings, DeviceIdentity identity) : ObservableObject
{
    private HubConnection? _connection;
    private string? _connectionUrl;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private TimeSpan _clockOffset;

    [ObservableProperty]
    public partial ConnectionStatus Status { get; private set; }

    [ObservableProperty]
    public partial PlayerView? View { get; private set; }

    public string? RoomCode { get; private set; }

    /// <summary>Raised on the main thread for every server update.</summary>
    public event EventHandler<GameUpdate>? Updated;

    /// <summary>Raised on the main thread when the room is gone (expired, closed, or our seat was lost).</summary>
    public event EventHandler<string>? RoomLost;

    /// <summary>Server time estimated from the last update; used for all countdowns.</summary>
    public DateTimeOffset ServerNow => DateTimeOffset.UtcNow + _clockOffset;

    public Task<HubResult> CreateRoomAsync(string displayName) =>
        EnterAsync(async (c, device) => await c.InvokeAsync<HubResult>(HubMethods.CreateRoom, device, displayName));

    public Task<HubResult> JoinRoomAsync(string code, string displayName) =>
        EnterAsync(async (c, device) => await c.InvokeAsync<HubResult>(HubMethods.JoinRoom, code.Trim().ToUpperInvariant(), device, displayName));

    public Task<HubResult> RejoinAsync(string code) =>
        EnterAsync(async (c, device) => await c.InvokeAsync<HubResult>(HubMethods.Rejoin, code, device));

    public async Task LeaveAsync()
    {
        var conn = _connection;
        RoomCode = null;
        settings.LastRoomCode = null;
        View = null;
        if (conn?.State == HubConnectionState.Connected)
        {
            try { await conn.InvokeAsync<HubResult>(HubMethods.LeaveRoom); } catch { /* best effort */ }
        }
    }

    public Task<HubResult> UpdateSettingsAsync(GameSettings s) => InvokeAsync(HubMethods.UpdateSettings, s);
    public Task<HubResult> StartRoundAsync() => InvokeAsync(HubMethods.StartRound);
    public Task<HubResult> SubmitNameAsync(string name) => InvokeAsync(HubMethods.SubmitName, name);
    public Task<HubResult> CloseSubmissionsAsync() => InvokeAsync(HubMethods.CloseSubmissions);
    public Task<HubResult> GuessAsync(Guid target, string guess) => InvokeAsync(HubMethods.MakeGuess, target, guess);
    public Task<HubResult> SendChatAsync(string text) => InvokeAsync(HubMethods.SendChat, text);

    private async Task<HubResult> EnterAsync(Func<HubConnection, string, Task<HubResult>> call)
    {
        try
        {
            var conn = await EnsureConnectedAsync();
            var device = await identity.GetAsync();
            var result = await call(conn, device);
            if (result.Ok)
            {
                RoomCode = result.RoomCode;
                settings.LastRoomCode = result.RoomCode;
            }
            return result;
        }
        catch (Exception ex)
        {
            return HubResult.Fail(ErrorCode.None, $"Couldn't reach the server at {settings.ServerUrl}. ({ex.Message})");
        }
    }

    private async Task<HubResult> InvokeAsync(string method, params object?[] args)
    {
        var conn = _connection;
        if (conn is null || conn.State != HubConnectionState.Connected)
            return HubResult.Fail(ErrorCode.None, "Not connected. Reconnecting…");
        try
        {
            return await conn.InvokeCoreAsync<HubResult>(method, args);
        }
        catch (Exception ex)
        {
            return HubResult.Fail(ErrorCode.None, $"Connection problem: {ex.Message}");
        }
    }

    private async Task<HubConnection> EnsureConnectedAsync()
    {
        await _connectGate.WaitAsync();
        try
        {
            var url = settings.ServerUrl;
            if (_connection is not null && _connectionUrl != url)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            _connection ??= Build(url);
            if (_connection.State == HubConnectionState.Disconnected)
            {
                SetStatus(ConnectionStatus.Connecting);
                try
                {
                    await _connection.StartAsync();
                }
                catch
                {
                    SetStatus(ConnectionStatus.Disconnected);
                    throw;
                }
                SetStatus(ConnectionStatus.Connected);
            }
            return _connection;
        }
        finally { _connectGate.Release(); }
    }

    private HubConnection Build(string url)
    {
        _connectionUrl = url;
        var conn = new HubConnectionBuilder()
            .WithUrl(url + HubMethods.Path)
            .WithAutomaticReconnect(new ForeverRetryPolicy())
            .Build();

        conn.On<GameUpdate>(HubMethods.Update, update => OnMain(() =>
        {
            if (RoomCode is null || !string.Equals(update.View.RoomCode, RoomCode, StringComparison.OrdinalIgnoreCase))
            {
                // Updates can arrive just before the Create/Join result; adopt the room they describe.
                RoomCode ??= update.View.RoomCode;
                if (!string.Equals(update.View.RoomCode, RoomCode, StringComparison.OrdinalIgnoreCase)) return;
            }
            _clockOffset = update.View.ServerTime - DateTimeOffset.UtcNow;
            View = update.View;
            Updated?.Invoke(this, update);
        }));

        conn.On<string>(HubMethods.RoomClosed, reason => OnMain(() => LoseRoom(reason)));

        conn.Reconnecting += _ => { SetStatus(ConnectionStatus.Reconnecting); return Task.CompletedTask; };
        conn.Reconnected += async _ =>
        {
            SetStatus(ConnectionStatus.Connected);
            await RejoinAfterReconnectAsync(conn);
        };
        conn.Closed += async _ =>
        {
            SetStatus(ConnectionStatus.Disconnected);
            // Automatic reconnect only covers established connections; keep trying while we're in a room.
            while (RoomCode is not null && ReferenceEquals(conn, _connection) && conn.State == HubConnectionState.Disconnected)
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                try
                {
                    SetStatus(ConnectionStatus.Reconnecting);
                    await conn.StartAsync();
                    SetStatus(ConnectionStatus.Connected);
                    await RejoinAfterReconnectAsync(conn);
                }
                catch
                {
                    SetStatus(ConnectionStatus.Disconnected);
                }
            }
        };
        return conn;
    }

    private async Task RejoinAfterReconnectAsync(HubConnection conn)
    {
        var code = RoomCode;
        if (code is null) return;
        try
        {
            var result = await conn.InvokeAsync<HubResult>(HubMethods.Rejoin, code, await identity.GetAsync());
            if (!result.Ok && result.Error is ErrorCode.RoomNotFound or ErrorCode.UnknownPlayer)
                OnMain(() => LoseRoom(result.Message ?? "The room is gone."));
        }
        catch
        {
            // The next reconnect attempt will retry.
        }
    }

    /// <summary>Call when the app returns to the foreground: the socket may have died while suspended.</summary>
    public async Task ResumeAsync()
    {
        if (RoomCode is null || _connection is null) return;
        if (_connection.State == HubConnectionState.Disconnected)
        {
            try
            {
                await EnsureConnectedAsync();
                await RejoinAfterReconnectAsync(_connection);
            }
            catch { /* Closed handler keeps retrying */ }
        }
    }

    private void LoseRoom(string reason)
    {
        if (RoomCode is null) return;
        RoomCode = null;
        settings.LastRoomCode = null;
        View = null;
        RoomLost?.Invoke(this, reason);
    }

    private void SetStatus(ConnectionStatus status) => OnMain(() => Status = status);

    private static void OnMain(Action action)
    {
        if (MainThread.IsMainThread) action();
        else MainThread.BeginInvokeOnMainThread(action);
    }

    private sealed class ForeverRetryPolicy : IRetryPolicy
    {
        private static readonly TimeSpan[] Delays = [TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];
        public TimeSpan? NextRetryDelay(RetryContext ctx) =>
            ctx.PreviousRetryCount < Delays.Length ? Delays[ctx.PreviousRetryCount] : TimeSpan.FromSeconds(5);
    }
}
