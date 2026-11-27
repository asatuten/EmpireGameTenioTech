using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;

namespace Empire.App.ViewModels;

public sealed record HistoryItem(string Title, string Subtitle, string Players, string Reveal)
{
    public string Accessible => $"{Title}. {Subtitle}. Players: {Players}. {Reveal.Replace("\n", ". ")}";
}

public sealed partial class HistoryViewModel(HistoryStore store, Feedback feedback) : ObservableObject
{
    public ObservableCollection<HistoryItem> Items { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; set; }

    public async Task LoadAsync()
    {
        Items.Clear();
        foreach (var r in await store.GetAllAsync())
        {
            var players = JsonSerializer.Deserialize<List<HistoryPlayer>>(r.PlayersJson) ?? [];
            var reveal = JsonSerializer.Deserialize<List<HistoryReveal>>(r.RevealJson) ?? [];
            Items.Add(new HistoryItem(
                $"Winner: {r.Winners}",
                $"{r.PlayedAtUtc.ToLocalTime():ddd d MMM yyyy, h:mm tt} · Room {r.RoomCode} · Round {r.RoundNumber}",
                string.Join(", ", players.Select(p => $"{p.Name} ({p.Score})")),
                string.Join("\n", reveal.Select(x => x.IsDecoy ? $"{x.Name}: decoy" : $"{x.Name}: {x.SubmittedBy}{(x.WasAutoAssigned ? " (auto)" : "")}"))));
        }
        IsEmpty = Items.Count == 0;
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        if (!await feedback.ConfirmAsync("Clear history?", "This deletes every saved round on this device.", "Clear")) return;
        await store.ClearAsync();
        await LoadAsync();
    }
}
