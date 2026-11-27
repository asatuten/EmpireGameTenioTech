using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

/// <summary>Rule variants editor, shared by the Lobby and Round Over screens. Read-only summary for non-hosts.</summary>
public sealed partial class HostSettingsViewModel(GameClient client) : ObservableObject
{
    public static IReadOnlyList<string> RevealOptions { get; } = ["Short", "Normal", "Long", "Always visible (easy)"];
    public static IReadOnlyList<string> TimerOptions { get; } = ["Off", "30 seconds", "60 seconds", "90 seconds", "120 seconds"];
    private static readonly int?[] TimerValues = [null, 30, 60, 90, 120];

    private bool _syncing;
    private GameSettings? _current;

    public IReadOnlyList<string> RevealChoices => RevealOptions;
    public IReadOnlyList<string> TimerChoices => TimerOptions;

    [ObservableProperty] public partial bool IsHost { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string? Error { get; set; }

    [ObservableProperty] public partial int DecoyCount { get; set; }
    [ObservableProperty] public partial int RevealIndex { get; set; }
    [ObservableProperty] public partial int SubmissionTimerIndex { get; set; }
    [ObservableProperty] public partial int TurnTimerIndex { get; set; }
    [ObservableProperty] public partial bool GuessLogVisible { get; set; }
    [ObservableProperty] public partial string CategoryPrompt { get; set; } = "";

    public string DecoyText => DecoyCount == 1 ? "1 decoy name" : $"{DecoyCount} decoy names";

    public void Apply(PlayerView view)
    {
        IsHost = view.HostId == view.YouId;
        var s = view.Settings;
        _current = s;

        _syncing = true;
        DecoyCount = s.DecoyCount;
        RevealIndex = (int)s.RevealMode;
        SubmissionTimerIndex = Array.IndexOf(TimerValues, s.SubmissionTimerSeconds);
        TurnTimerIndex = Array.IndexOf(TimerValues, s.TurnTimerSeconds);
        GuessLogVisible = s.GuessLogVisible;
        if (CategoryPrompt.Trim() != (s.CategoryPrompt ?? "")) CategoryPrompt = s.CategoryPrompt ?? "";
        _syncing = false;

        Summary = string.Join("\n", new[]
        {
            s.CategoryPrompt is { } c ? $"Category: {c}" : null,
            $"Decoys: {s.DecoyCount}",
            $"Reveal: {RevealOptions[(int)s.RevealMode]}",
            $"Submission timer: {TimerOptions[Array.IndexOf(TimerValues, s.SubmissionTimerSeconds)]}",
            $"Turn timer: {TimerOptions[Array.IndexOf(TimerValues, s.TurnTimerSeconds)]}",
            $"Guess log: {(s.GuessLogVisible ? "visible" : "hidden (memory mode)")}",
        }.Where(x => x is not null));
    }

    partial void OnDecoyCountChanged(int value) { OnPropertyChanged(nameof(DecoyText)); Push(); }
    partial void OnRevealIndexChanged(int value) => Push();
    partial void OnSubmissionTimerIndexChanged(int value) => Push();
    partial void OnTurnTimerIndexChanged(int value) => Push();
    partial void OnGuessLogVisibleChanged(bool value) => Push();

    [RelayCommand]
    private void CommitCategory() => Push();

    private async void Push()
    {
        if (_syncing || !IsHost || _current is null) return;
        if (RevealIndex < 0 || SubmissionTimerIndex < 0 || TurnTimerIndex < 0) return;
        var settings = new GameSettings
        {
            DecoyCount = Math.Clamp(DecoyCount, 0, GameSettings.MaxDecoys),
            RevealMode = (RevealMode)RevealIndex,
            SubmissionTimerSeconds = TimerValues[SubmissionTimerIndex],
            TurnTimerSeconds = TimerValues[TurnTimerIndex],
            GuessLogVisible = GuessLogVisible,
            CategoryPrompt = string.IsNullOrWhiteSpace(CategoryPrompt) ? null : CategoryPrompt.Trim(),
        };
        if (settings == _current) return;
        var result = await client.UpdateSettingsAsync(settings);
        Error = result.Ok ? null : result.Message;
    }
}
