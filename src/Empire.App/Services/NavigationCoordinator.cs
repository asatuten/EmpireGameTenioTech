using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.Services;

/// <summary>
/// The server's phase decides which room screen is showing. Keeps exactly one room page above Home
/// and swaps it as the phase changes; also records finished rounds in history.
/// </summary>
public sealed class NavigationCoordinator
{
    public const string Lobby = "lobby", Submit = "submit", Reveal = "reveal", Game = "game", RoundOver = "roundover",
        History = "history", Settings = "settings";

    private readonly GameClient _client;
    private readonly HistoryStore _history;
    private readonly Feedback _feedback;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _roomRoute;

    public NavigationCoordinator(GameClient client, HistoryStore history, Feedback feedback)
    {
        _client = client;
        _history = history;
        _feedback = feedback;
        _client.Updated += (_, u) => _ = OnUpdateAsync(u);
        _client.RoomLost += (_, reason) => _ = OnRoomLostAsync(reason);
    }

    /// <summary>True while the coordinator itself is navigating (so the shell lets the pop through).</summary>
    public bool IsNavigating { get; private set; }

    public bool InRoom => _roomRoute is not null;

    public static string RouteFor(Empire.Core.Phase phase) => phase switch
    {
        Empire.Core.Phase.Lobby => Lobby,
        Empire.Core.Phase.Submitting => Submit,
        Empire.Core.Phase.Revealing => Reveal,
        Empire.Core.Phase.Guessing => Game,
        _ => RoundOver,
    };

    private async Task OnUpdateAsync(GameUpdate update)
    {
        if (update.View.Phase == Empire.Core.Phase.RoundOver)
        {
            try { await _history.SaveAsync(update.View); } catch { /* history is best effort */ }
        }
        await SyncAsync();
    }

    private async Task SyncAsync()
    {
        await _gate.WaitAsync();
        try
        {
            // Phases can change faster than navigation animates; loop until we match the latest view.
            while (_client.View is { } view)
            {
                var target = RouteFor(view.Phase);
                if (target == _roomRoute) break;
                await NavigateAsync(async () =>
                {
                    if (_roomRoute is null)
                    {
                        await Shell.Current.GoToAsync("//home", false);
                        await Shell.Current.GoToAsync(target, true);
                    }
                    else
                    {
                        await Shell.Current.GoToAsync($"../{target}", true);
                    }
                });
                _roomRoute = target;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task LeaveRoomAsync()
    {
        await _client.LeaveAsync();
        await ExitToHomeAsync();
    }

    private async Task OnRoomLostAsync(string reason)
    {
        await ExitToHomeAsync();
        await _feedback.AlertAsync("Room closed", reason);
    }

    private async Task ExitToHomeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _roomRoute = null;
            await NavigateAsync(() => Shell.Current.GoToAsync("//home", true));
        }
        finally { _gate.Release(); }
    }

    private async Task NavigateAsync(Func<Task> navigation)
    {
        IsNavigating = true;
        try { await navigation(); }
        finally { IsNavigating = false; }
    }
}
