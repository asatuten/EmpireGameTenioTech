using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

public sealed partial class HomeViewModel(GameClient client, AppSettings settings) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateRoomCommand), nameof(JoinRoomCommand))]
    public partial string DisplayName { get; set; } = settings.DisplayName;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(JoinRoomCommand))]
    public partial string RoomCode { get; set; } = "";

    [ObservableProperty] public partial string? Error { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateRoomCommand), nameof(JoinRoomCommand), nameof(RejoinCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string? LastRoomCode { get; set; }
    [ObservableProperty] public partial string ServerLabel { get; set; } = "";

#if DEBUG
    private static bool _autoJoinDone;
#endif

    /// <summary>
    /// DEBUG only: EMPIRE_AUTOJOIN=CODE and EMPIRE_NAME=Name (pass as SIMCTL_CHILD_EMPIRE_AUTOJOIN etc. to
    /// `xcrun simctl launch`) join a room on launch, which makes multi-simulator testing quicker.
    /// </summary>
    public async Task TryAutoJoinAsync()
    {
#if DEBUG
        if (_autoJoinDone) return;
        _autoJoinDone = true;
        var code = Environment.GetEnvironmentVariable("EMPIRE_AUTOJOIN");
        var name = Environment.GetEnvironmentVariable("EMPIRE_NAME");
        if (string.IsNullOrWhiteSpace(code)) return;
        if (!string.IsNullOrWhiteSpace(name)) DisplayName = name;
        RoomCode = code;
        if (JoinRoomCommand.CanExecute(null)) await JoinRoomCommand.ExecuteAsync(null);
#else
        await Task.CompletedTask;
#endif
    }

    public void Refresh()
    {
        LastRoomCode = client.RoomCode is null ? settings.LastRoomCode : null;
        ServerLabel = $"Server: {settings.ServerUrl}";
    }

    partial void OnRoomCodeChanged(string value)
    {
        var upper = value.ToUpperInvariant();
        if (upper != value) RoomCode = upper;
    }

    private bool HasName => !string.IsNullOrWhiteSpace(DisplayName);
    private bool CanCreate() => HasName && !IsBusy;
    private bool CanJoin() => HasName && !IsBusy && RoomCode.Trim().Length == 5;
    private bool CanRejoin() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateRoomAsync() => EnterAsync(() => client.CreateRoomAsync(DisplayName.Trim()));

    [RelayCommand(CanExecute = nameof(CanJoin))]
    private Task JoinRoomAsync() => EnterAsync(() => client.JoinRoomAsync(RoomCode, DisplayName.Trim()));

    [RelayCommand(CanExecute = nameof(CanRejoin))]
    private async Task RejoinAsync()
    {
        if (LastRoomCode is not { } code) return;
        await EnterAsync(() => client.RejoinAsync(code));
        if (Error is not null)
        {
            settings.LastRoomCode = null;
            LastRoomCode = null;
        }
    }

    [RelayCommand]
    private Task OpenHistoryAsync() => Shell.Current.GoToAsync(NavigationCoordinator.History);

    [RelayCommand]
    private Task OpenSettingsAsync() => Shell.Current.GoToAsync(NavigationCoordinator.Settings);

    private async Task EnterAsync(Func<Task<HubResult>> action)
    {
        IsBusy = true;
        Error = null;
        try
        {
            if (HasName) settings.DisplayName = DisplayName;
            var result = await action();
            if (!result.Ok) Error = result.Error == ErrorCode.UnknownPlayer ? "Your seat in that room is gone." : result.Message;
            else RoomCode = "";
        }
        finally { IsBusy = false; }
    }
}
