using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

public sealed record RevealRow(string Name, string Who, bool IsDecoy, bool IsWinner)
{
    public string Accessible => IsDecoy ? $"{Name} was a decoy" : $"{Name} was {Who}{(IsWinner ? ", a winner" : "")}";
}

public sealed record ScoreRow(string Name, int Score, bool WonThisRound)
{
    public string ScoreText => $"{Score}";
    public string Accessible => $"{Name}: {Score} point{(Score == 1 ? "" : "s")}{(WonThisRound ? ", won this round" : "")}";
}

public sealed partial class RoundOverViewModel(GameClient client, NavigationCoordinator nav, Feedback feedback)
    : RoomViewModel(client, nav, feedback)
{
    public ObservableCollection<RevealRow> Reveal { get; } = [];
    public ObservableCollection<ScoreRow> Scores { get; } = [];
    public HostSettingsViewModel Settings { get; } = new(client);

    [ObservableProperty] public partial string Headline { get; set; } = "";
    [ObservableProperty] public partial string Subline { get; set; } = "";
    [ObservableProperty] public partial bool IWon { get; set; }
    [ObservableProperty] public partial string WaitingText { get; set; } = "";

    protected override void OnViewChanged(PlayerView? previous, PlayerView view, IReadOnlyList<GameEvent> events)
    {
        if (view.Result is not { } result) return;
        var winners = result.WinnerIds.Select(Name).ToList();
        IWon = result.WinnerIds.Contains(view.YouId);
        Headline = IWon
            ? winners.Count > 1 ? "You share the throne!" : "You are the last emperor!"
            : winners.Count > 1 ? $"{string.Join(" & ", winners)} share the throne" : $"Emperor {winners.FirstOrDefault()} wins!";
        Subline = result.Reason == RoundEndReason.NotEnoughConnectedEmperors
            ? "Too few emperors were still connected, so the largest empire won."
            : $"Round {result.RoundNumber} is over.";

        Reveal.Clear();
        foreach (var e in result.Entries.OrderBy(e => e.IsDecoy).ThenBy(e => e.SubmitterName))
        {
            var who = e.IsDecoy ? "Decoy" : e.SubmitterName + (e.WasAutoAssigned ? " (auto)" : "");
            Reveal.Add(new RevealRow(e.Name, who, e.IsDecoy, e.SubmitterId is { } id && result.WinnerIds.Contains(id)));
        }

        Scores.Clear();
        foreach (var p in view.Players.OrderByDescending(p => p.Score).ThenBy(p => p.Seat))
            Scores.Add(new ScoreRow(p.HasLeft ? $"{p.DisplayName} (left)" : p.DisplayName, p.Score, result.WinnerIds.Contains(p.Id)));

        Settings.Apply(view);
        WaitingText = IsHost ? "" : $"Waiting for {Name(view.HostId ?? Guid.Empty)} to start the next round…";
    }

    [RelayCommand]
    private Task PlayAgainAsync() => RunAsync(Client.StartRoundAsync);
}
