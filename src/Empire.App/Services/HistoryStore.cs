using System.Text.Json;
using Empire.Core.Contracts;
using SQLite;

namespace Empire.App.Services;

public sealed class RoundRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    /// <summary>Room code + round number + server date, so the same round is never stored twice.</summary>
    [Indexed(Unique = true)]
    public string Key { get; set; } = "";

    public DateTime PlayedAtUtc { get; set; }
    public string RoomCode { get; set; } = "";
    public int RoundNumber { get; set; }
    public string Winners { get; set; } = "";
    public string PlayersJson { get; set; } = "[]";
    public string RevealJson { get; set; } = "[]";
}

public sealed record HistoryPlayer(string Name, int Score, bool Won);
public sealed record HistoryReveal(string Name, string? SubmittedBy, bool IsDecoy, bool WasAutoAssigned);

/// <summary>Local SQLite history of finished rounds.</summary>
public sealed class HistoryStore
{
    private readonly SQLiteAsyncConnection _db = new(Path.Combine(FileSystem.AppDataDirectory, "empire-history.db3"));
    private bool _initialized;

    private async Task InitAsync()
    {
        if (_initialized) return;
        await _db.CreateTableAsync<RoundRecord>();
        _initialized = true;
    }

    public async Task SaveAsync(PlayerView view)
    {
        if (view.Result is not { } result) return;
        await InitAsync();

        var key = $"{view.RoomCode}-{result.RoundNumber}-{view.ServerTime.UtcDateTime:yyyyMMdd}";
        if (await _db.Table<RoundRecord>().Where(r => r.Key == key).CountAsync() > 0) return;

        var names = view.Players.ToDictionary(p => p.Id, p => p.DisplayName);
        var record = new RoundRecord
        {
            Key = key,
            PlayedAtUtc = view.ServerTime.UtcDateTime,
            RoomCode = view.RoomCode,
            RoundNumber = result.RoundNumber,
            Winners = string.Join(", ", result.WinnerIds.Select(id => names.GetValueOrDefault(id, "?"))),
            PlayersJson = JsonSerializer.Serialize(view.Players.Where(p => p.InRound)
                .Select(p => new HistoryPlayer(p.DisplayName, p.Score, result.WinnerIds.Contains(p.Id))).ToList()),
            RevealJson = JsonSerializer.Serialize(result.Entries
                .Select(e => new HistoryReveal(e.Name, e.SubmitterName, e.IsDecoy, e.WasAutoAssigned)).ToList()),
        };
        await _db.InsertAsync(record);
    }

    public async Task<List<RoundRecord>> GetAllAsync()
    {
        await InitAsync();
        return await _db.Table<RoundRecord>().OrderByDescending(r => r.PlayedAtUtc).ToListAsync();
    }

    public async Task ClearAsync()
    {
        await InitAsync();
        await _db.DeleteAllAsync<RoundRecord>();
    }
}
