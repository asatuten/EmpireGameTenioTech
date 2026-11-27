using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Empire.App.Services;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

public sealed partial class RevealViewModel(GameClient client, NavigationCoordinator nav, Feedback feedback)
    : RoomViewModel(client, nav, feedback)
{
    private double _totalSeconds;

    public ObservableCollection<string> Names { get; } = [];

    [ObservableProperty] public partial string Countdown { get; set; } = "";
    [ObservableProperty] public partial double Progress { get; set; } = 1;
    [ObservableProperty] public partial bool IsFinalSeconds { get; set; }
    [ObservableProperty] public partial string? YourName { get; set; }

    /// <summary>Raised once per second during the last five seconds so the page can pulse the countdown.</summary>
    public event EventHandler? FinalSecond;

    protected override void OnViewChanged(PlayerView? previous, PlayerView view, IReadOnlyList<Empire.Core.GameEvent> events)
    {
        YourName = view.YourName;
        var list = view.NameList ?? [];
        if (!Names.SequenceEqual(list))
        {
            Names.Clear();
            foreach (var n in list) Names.Add(n);
        }
        if (view.PhaseDeadline is { } d && _totalSeconds == 0)
            _totalSeconds = Math.Max(1, (d - Client.ServerNow).TotalSeconds);
    }

    protected override void OnTick()
    {
        var remaining = Remaining(View?.PhaseDeadline);
        var text = Format(remaining);
        if (remaining is { } r)
        {
            Progress = _totalSeconds > 0 ? Math.Clamp(r.TotalSeconds / _totalSeconds, 0, 1) : 0;
            IsFinalSeconds = r.TotalSeconds <= 5;
            if (IsFinalSeconds && text != Countdown && r > TimeSpan.Zero) FinalSecond?.Invoke(this, EventArgs.Empty);
        }
        Countdown = text;
    }
}
