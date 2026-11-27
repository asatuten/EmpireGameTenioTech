using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

public sealed partial class SubmitViewModel(GameClient client, NavigationCoordinator nav, Feedback feedback)
    : RoomViewModel(client, nav, feedback)
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial string NameEntry { get; set; } = "";

    [ObservableProperty] public partial string? Category { get; set; }
    [ObservableProperty] public partial bool HasSubmitted { get; set; }
    [ObservableProperty] public partial string? YourName { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Countdown { get; set; } = "";
    [ObservableProperty] public partial bool HasTimer { get; set; }

    public int MaxLength => GameEngine.MaxNameLength;

    protected override void OnViewChanged(PlayerView? previous, PlayerView view, IReadOnlyList<GameEvent> events)
    {
        Category = view.Settings.CategoryPrompt;
        YourName = view.YourName;
        HasSubmitted = view.YourName is not null;
        ProgressText = $"{view.SubmittedCount} of {view.ParticipantCount} have submitted";
        Progress = view.ParticipantCount == 0 ? 0 : (double)view.SubmittedCount / view.ParticipantCount;
        HasTimer = view.PhaseDeadline is not null;
        SubmitCommand.NotifyCanExecuteChanged();
    }

    protected override void OnTick() => Countdown = Format(Remaining(View?.PhaseDeadline));

    private bool CanSubmit() => !HasSubmitted && NameEntry.Trim().Length >= GameEngine.MinNameLength;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private Task SubmitAsync() => RunAsync(() => Client.SubmitNameAsync(NameEntry.Trim()));

    [RelayCommand]
    private async Task CloseSubmissionsAsync()
    {
        if (await Feedback.ConfirmAsync("Start now?", "Anyone who hasn't submitted gets a random name.", "Start"))
            await RunAsync(Client.CloseSubmissionsAsync);
    }
}
