using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.App.ViewModels;

public sealed record EmpireItem(
    Guid EmperorId,
    string Name,
    bool IsMe,
    bool IsCurrentTurn,
    bool IsConnected,
    int Size,
    string SubjectsText,
    bool CanTarget,
    bool IsSelected,
    bool IsMyEmpire)
{
    public bool HasSubjects => SubjectsText.Length > 0;
    public string SizeText => Size == 1 ? "Empire of 1" : $"Empire of {Size}";
    public string Badge => IsCurrentTurn ? "👑 Turn" : IsConnected ? "" : "Away";
    public string Accessible =>
        $"{Name}{(IsMe ? " (you)" : "")}, {SizeText}{(IsCurrentTurn ? ", taking their turn" : "")}{(IsConnected ? "" : ", disconnected")}" +
        $"{(HasSubjects ? ". Subjects: " + SubjectsText.Replace("\n", ", ") : "")}{(CanTarget ? ". Double tap to target." : "")}";
}

public sealed record LogItem(string Text, bool Correct);
public sealed record ChatItem(string Sender, string Text, bool IsMine);

public sealed partial class GameViewModel(GameClient client, NavigationCoordinator nav, Feedback feedback)
    : RoomViewModel(client, nav, feedback)
{
    public ObservableCollection<EmpireItem> Empires { get; } = [];
    public ObservableCollection<LogItem> Log { get; } = [];
    public ObservableCollection<ChatItem> Chat { get; } = [];
    public ObservableCollection<string> NameList { get; } = [];

    [ObservableProperty] public partial string TurnText { get; set; } = "";
    [ObservableProperty] public partial bool IsMyTurn { get; set; }
    [ObservableProperty] public partial bool IsEmperor { get; set; }
    [ObservableProperty] public partial string TurnCountdown { get; set; } = "";
    [ObservableProperty] public partial double TurnProgress { get; set; }
    [ObservableProperty] public partial bool HasTurnTimer { get; set; }
    [ObservableProperty] public partial string MyStatus { get; set; } = "";
    [ObservableProperty] public partial string? YourName { get; set; }
    [ObservableProperty] public partial bool HasNameList { get; set; }
    [ObservableProperty] public partial bool LogHidden { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuessCommand))]
    public partial Guid? SelectedTargetId { get; set; }

    [ObservableProperty] public partial string GuessPrompt { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GuessCommand))]
    public partial string GuessText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendChatCommand))]
    public partial string ChatText { get; set; } = "";

    [ObservableProperty] public partial string ActiveTab { get; set; } = "empires";
    [ObservableProperty] public partial int UnreadChat { get; set; }
    [ObservableProperty] public partial string ToastText { get; set; } = "";

    public bool IsEmpiresTab => ActiveTab == "empires";
    public bool IsLogTab => ActiveTab == "log";
    public bool IsChatTab => ActiveTab == "chat";
    public string ChatTabTitle => UnreadChat > 0 ? $"Chat ({UnreadChat})" : "Chat";

    /// <summary>For page animations.</summary>
    public event EventHandler? TurnStarted;
    public event EventHandler<bool>? GuessResolved;
    public event EventHandler? ToastRaised;

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsEmpiresTab));
        OnPropertyChanged(nameof(IsLogTab));
        OnPropertyChanged(nameof(IsChatTab));
        if (value == "chat") UnreadChat = 0;
    }

    partial void OnUnreadChatChanged(int value) => OnPropertyChanged(nameof(ChatTabTitle));

    [RelayCommand]
    private void ShowTab(string tab) => ActiveTab = tab;

    protected override void OnViewChanged(PlayerView? previous, PlayerView view, IReadOnlyList<GameEvent> events)
    {
        var me = view.Players.First(p => p.Id == view.YouId);
        var myEmperor = me.EmperorId ?? me.Id;
        IsEmperor = myEmperor == me.Id;
        IsMyTurn = view.CurrentTurnId == me.Id;
        YourName = view.YourName;
        HasTurnTimer = view.TurnDeadline is not null;
        LogHidden = !view.Settings.GuessLogVisible;

        TurnText = view.CurrentTurnId switch
        {
            null => "Waiting for an emperor to reconnect…",
            var id when id == me.Id => "Your turn! Pick an emperor and name them.",
            var id when id == myEmperor => $"Your emperor {Name(id.Value)} is guessing",
            var id => $"{Name(id.Value)} is guessing",
        };
        MyStatus = IsEmperor
            ? $"You rule an empire of {view.Players.First(p => p.Id == me.Id).EmpireSize}"
            : $"You serve Emperor {Name(myEmperor)}. Advise them in chat.";

        if (SelectedTargetId is { } sel && (!IsMyTurn || view.Players.FirstOrDefault(p => p.Id == sel)?.EmperorId != sel))
            SelectedTargetId = null;

        RebuildEmpires(view, myEmperor);
        RebuildLog(view);
        RebuildChat(view, previous);

        var list = view.NameList ?? [];
        HasNameList = list.Count > 0;
        if (!NameList.SequenceEqual(list)) { NameList.Clear(); foreach (var n in list) NameList.Add(n); }

        foreach (var e in events)
        {
            if (e is { Kind: GameEventKind.GuessMade, ActorId: { } g, TargetId: { } t })
            {
                var correct = e.Correct == true;
                ShowToast(correct
                    ? $"{Name(g)} guessed {Name(t)} is “{e.Text}”: correct! {Name(t)}'s empire falls."
                    : $"{Name(g)} guessed {Name(t)} is “{e.Text}”: wrong.");
                GuessResolved?.Invoke(this, correct);
                var involvesMe = g == me.Id || t == me.Id || g == myEmperor || t == myEmperor;
                if (involvesMe) { if (correct) Feedback.CorrectGuess(); else Feedback.WrongGuess(); }
            }
            else if (e is { Kind: GameEventKind.TurnTimedOut, ActorId: { } who })
            {
                ShowToast($"{Name(who)} ran out of time.");
            }
        }

        if (IsMyTurn && previous?.CurrentTurnId != me.Id)
        {
            Feedback.YourTurn();
            TurnStarted?.Invoke(this, EventArgs.Empty);
        }
        else if (previous is not null && previous.CurrentTurnId != view.CurrentTurnId)
        {
            TurnStarted?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RebuildEmpires(PlayerView view, Guid myEmperor)
    {
        var emperors = view.Players.Where(p => p.InRound && p.EmperorId == p.Id)
            .OrderByDescending(p => p.Id == view.CurrentTurnId)
            .ThenByDescending(p => p.EmpireSize)
            .ThenBy(p => p.Seat);

        Empires.Clear();
        foreach (var e in emperors)
        {
            var subjects = view.Players.Where(p => p.EmperorId == e.Id && p.Id != e.Id)
                .Select(p => $"• {p.DisplayName}: {p.RevealedName}");
            Empires.Add(new EmpireItem(
                e.Id, e.DisplayName, e.Id == view.YouId, e.Id == view.CurrentTurnId, e.IsConnected && !e.HasLeft,
                e.EmpireSize, string.Join("\n", subjects),
                CanTarget: IsMyTurn && e.Id != view.YouId,
                IsSelected: SelectedTargetId == e.Id,
                IsMyEmpire: e.Id == myEmperor));
        }
        GuessPrompt = SelectedTargetId is { } t ? $"Who is {Name(t)}?" : "Tap an emperor to target them";
    }

    private void RebuildLog(PlayerView view)
    {
        if (Log.Count == view.Log.Count) return;
        Log.Clear();
        foreach (var g in view.Log.Reverse())
            Log.Add(new LogItem($"{Name(g.GuesserId)} → {Name(g.TargetId)}: “{g.Guess}” {(g.Correct ? "✓" : "✗")}", g.Correct));
    }

    private void RebuildChat(PlayerView view, PlayerView? previous)
    {
        if (Chat.Count == view.Chat.Count && previous is not null) return;
        var newMessages = view.Chat.Count - Chat.Count;
        Chat.Clear();
        foreach (var m in view.Chat)
            Chat.Add(new ChatItem(m.SenderId == view.YouId ? "You" : Name(m.SenderId), m.Text, m.SenderId == view.YouId));
        if (previous is not null && !IsChatTab && newMessages > 0 && view.Chat[^1].SenderId != view.YouId) UnreadChat += newMessages;
    }

    private void ShowToast(string text)
    {
        ToastText = text;
        ToastRaised?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnTick()
    {
        var remaining = Remaining(View?.TurnDeadline);
        TurnCountdown = Format(remaining);
        var total = View?.Settings.TurnTimerSeconds ?? 0;
        TurnProgress = remaining is { } r && total > 0 ? Math.Clamp(r.TotalSeconds / total, 0, 1) : 0;
    }

    [RelayCommand]
    private void SelectTarget(EmpireItem item)
    {
        if (!item.CanTarget) return;
        SelectedTargetId = SelectedTargetId == item.EmperorId ? null : item.EmperorId;
        if (View is { } v) RebuildEmpires(v, v.Players.First(p => p.Id == v.YouId).EmperorId ?? v.YouId);
    }

    private bool CanGuess() => SelectedTargetId is not null && !string.IsNullOrWhiteSpace(GuessText);

    [RelayCommand(CanExecute = nameof(CanGuess))]
    private async Task GuessAsync()
    {
        if (SelectedTargetId is not { } target) return;
        var guess = GuessText.Trim();
        if (!await Feedback.ConfirmAsync("Confirm guess", $"Is {Name(target)} “{guess}”?", "Guess")) return;
        await RunAsync(() => Client.GuessAsync(target, guess));
        if (Error is null)
        {
            GuessText = "";
            SelectedTargetId = null;
        }
    }

    private bool CanSendChat() => !string.IsNullOrWhiteSpace(ChatText);

    [RelayCommand(CanExecute = nameof(CanSendChat))]
    private async Task SendChatAsync()
    {
        var text = ChatText.Trim();
        ChatText = "";
        var result = await Client.SendChatAsync(text);
        if (!result.Ok) { Error = result.Message; ChatText = text; }
    }
}
