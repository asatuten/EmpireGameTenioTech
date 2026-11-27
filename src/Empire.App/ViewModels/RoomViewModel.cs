using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

/// <summary>Shared plumbing for every in-room screen: live view, countdown ticker, connection banner, leave.</summary>
public abstract partial class RoomViewModel(GameClient client, NavigationCoordinator nav, Feedback feedback) : ObservableObject
{
    protected GameClient Client { get; } = client;
    protected NavigationCoordinator Nav { get; } = nav;
    protected Feedback Feedback { get; } = feedback;
    private IDispatcherTimer? _timer;

    [ObservableProperty] public partial PlayerView? View { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool ShowConnectionBanner { get; set; }
    [ObservableProperty] public partial string ConnectionText { get; set; } = "";

    public Guid MyId => View?.YouId ?? Guid.Empty;
    public bool IsHost => View is { } v && v.HostId == v.YouId;
    public string RoomCode => View?.RoomCode ?? "";
    public string Name(Guid id) => View?.Players.FirstOrDefault(p => p.Id == id)?.DisplayName ?? "?";

    public void Activate()
    {
        Client.Updated += OnUpdated;
        Client.PropertyChanged += OnClientPropertyChanged;
        UpdateConnection();
        if (Client.View is { } v) Apply(v, []);

        _timer ??= Application.Current!.Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    public void Deactivate()
    {
        Client.Updated -= OnUpdated;
        Client.PropertyChanged -= OnClientPropertyChanged;
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
        }
    }

    private void OnUpdated(object? sender, GameUpdate u) => Apply(u.View, u.Events);

    private void Apply(PlayerView view, IReadOnlyList<GameEvent> events)
    {
        var previous = View;
        View = view;
        OnPropertyChanged(nameof(IsHost));
        OnPropertyChanged(nameof(RoomCode));
        OnViewChanged(previous, view, events);
        OnTick();
    }

    private void OnClientPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameClient.Status)) UpdateConnection();
    }

    private void UpdateConnection()
    {
        ShowConnectionBanner = Client.Status != ConnectionStatus.Connected;
        ConnectionText = Client.Status switch
        {
            ConnectionStatus.Reconnecting or ConnectionStatus.Connecting => "Reconnecting…",
            ConnectionStatus.Disconnected => "Connection lost. Retrying…",
            _ => "",
        };
    }

    private void OnTimerTick(object? sender, EventArgs e) => OnTick();

    protected abstract void OnViewChanged(PlayerView? previous, PlayerView view, IReadOnlyList<GameEvent> events);

    /// <summary>Called ~4×/s to refresh countdowns.</summary>
    protected virtual void OnTick() { }

    protected TimeSpan? Remaining(DateTimeOffset? deadline) =>
        deadline is { } d ? (d - Client.ServerNow) is var r && r > TimeSpan.Zero ? r : TimeSpan.Zero : null;

    protected static string Format(TimeSpan? t) => t is { } r ? $"{(int)Math.Ceiling(r.TotalSeconds)}" : "";

    protected async Task RunAsync(Func<Task<HubResult>> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        Error = null;
        try
        {
            var result = await action();
            if (!result.Ok) Error = result.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task LeaveAsync()
    {
        var inRound = View?.Phase is Empire.Core.Phase.Submitting or Empire.Core.Phase.Revealing or Empire.Core.Phase.Guessing;
        var ok = await Feedback.ConfirmAsync("Leave room?",
            inRound ? "You'll stay in this round as a sitting duck until it ends." : "You can rejoin with the room code.",
            "Leave");
        if (ok) await Nav.LeaveRoomAsync();
    }
}
