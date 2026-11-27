using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

public sealed record PlayerRow(Guid Id, string Name, string Detail, bool IsHost, bool IsMe, bool IsConnected)
{
    public string Tags => string.Join(" · ", new[] { IsHost ? "Host" : null, IsMe ? "You" : null, IsConnected ? null : "Away" }.Where(t => t is not null));
    public string Accessible => $"{Name}{(IsHost ? ", host" : "")}{(IsMe ? ", you" : "")}{(IsConnected ? "" : ", disconnected")}. {Detail}";
}

public sealed partial class LobbyViewModel(GameClient client, NavigationCoordinator nav, Feedback feedback, IShare share)
    : RoomViewModel(client, nav, feedback)
{
    public ObservableCollection<PlayerRow> Players { get; } = [];
    public HostSettingsViewModel Settings { get; } = new(client);

    [ObservableProperty] public partial string PlayerCountText { get; set; } = "";
    [ObservableProperty] public partial bool CanStart { get; set; }
    [ObservableProperty] public partial string StartHint { get; set; } = "";

    protected override void OnViewChanged(PlayerView? previous, PlayerView view, IReadOnlyList<GameEvent> events)
    {
        Players.Clear();
        foreach (var p in view.Players.Where(p => !p.HasLeft))
        {
            var detail = p.Score > 0 ? $"{p.Score} point{(p.Score == 1 ? "" : "s")}" : "";
            Players.Add(new PlayerRow(p.Id, p.DisplayName, detail, p.IsHost, p.Id == view.YouId, p.IsConnected));
        }
        var count = Players.Count;
        var missing = GameEngine.MinPlayers - count;
        PlayerCountText = $"{count} of {GameEngine.MaxPlayers} players";
        CanStart = IsHost && count is >= GameEngine.MinPlayers and <= GameEngine.MaxPlayers;
        StartHint = missing > 0
            ? $"Waiting for {missing} more player{(missing == 1 ? "" : "s")} (4 minimum)…"
            : IsHost ? "Everyone here? Start the round." : $"Waiting for {Name(view.HostId ?? Guid.Empty)} to start…";
        Settings.Apply(view);
    }

    [RelayCommand]
    private Task StartAsync() => RunAsync(Client.StartRoundAsync);

    [RelayCommand]
    private Task ShareAsync() => share.RequestAsync(new ShareTextRequest
    {
        Title = "Join my Empire game",
        Text = $"Join my game of Empire! Open the app and enter room code {RoomCode}",
    });
}
