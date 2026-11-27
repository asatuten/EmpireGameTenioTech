using System.Collections.Immutable;

namespace Empire.Core;

public enum Phase
{
    Lobby,
    Submitting,
    Revealing,
    Guessing,
    RoundOver,
}

public enum RevealMode
{
    Short,
    Normal,
    Long,
    /// <summary>Easy mode: the list stays visible for the whole guessing phase.</summary>
    AlwaysVisible,
}

public enum RoundEndReason
{
    LastEmperorStanding,
    NotEnoughConnectedEmperors,
}

public sealed record GameSettings
{
    public static readonly ImmutableArray<int> AllowedTimerSeconds = [30, 60, 90, 120];
    public const int MaxDecoys = 3;
    public const int MaxCategoryPromptLength = 100;

    public int DecoyCount { get; init; } = 1;
    public RevealMode RevealMode { get; init; } = RevealMode.Normal;

    /// <summary>Null means the timer is off.</summary>
    public int? SubmissionTimerSeconds { get; init; } = 90;

    /// <summary>Null means the timer is off.</summary>
    public int? TurnTimerSeconds { get; init; } = 60;

    public bool GuessLogVisible { get; init; } = true;
    public string? CategoryPrompt { get; init; }

    public static GameSettings Default { get; } = new();

    public string? Validate()
    {
        if (DecoyCount is < 0 or > MaxDecoys) return $"Decoy count must be between 0 and {MaxDecoys}.";
        if (!Enum.IsDefined(RevealMode)) return "Unknown reveal mode.";
        if (SubmissionTimerSeconds is { } s && !AllowedTimerSeconds.Contains(s)) return "Invalid submission timer.";
        if (TurnTimerSeconds is { } t && !AllowedTimerSeconds.Contains(t)) return "Invalid turn timer.";
        if (CategoryPrompt is { Length: > MaxCategoryPromptLength }) return $"Category prompt must be at most {MaxCategoryPromptLength} characters.";
        return null;
    }

    public GameSettings Sanitized() => this with
    {
        CategoryPrompt = string.IsNullOrWhiteSpace(CategoryPrompt) ? null : CategoryPrompt.Trim(),
    };

    /// <summary>Reveal window length for a list of <paramref name="nameCount"/> names. Null in AlwaysVisible mode.</summary>
    public TimeSpan? RevealDuration(int nameCount) => RevealMode switch
    {
        RevealMode.Short => TimeSpan.FromSeconds(10 + 2 * nameCount),
        RevealMode.Normal => TimeSpan.FromSeconds(20 + 3 * nameCount),
        RevealMode.Long => TimeSpan.FromSeconds(30 + 5 * nameCount),
        _ => null,
    };
}

public sealed record Player
{
    public required Guid Id { get; init; }

    /// <summary>Private rejoin credential. Never projected to clients.</summary>
    public required string DeviceId { get; init; }

    public required string DisplayName { get; init; }

    /// <summary>Monotonic join sequence; defines seat order and seniority for host succession.</summary>
    public required int Seat { get; init; }

    public bool IsConnected { get; init; } = true;
    public DateTimeOffset? DisconnectedAt { get; init; }

    /// <summary>
    /// True once the player has explicitly left or their disconnect grace period has expired.
    /// Mid-round the seat is kept (they can still be guessed and absorbed); outside a round they are removed.
    /// </summary>
    public bool HasLeft { get; init; }

    public int Score { get; init; }

    /// <summary>"Connected" for the purpose of the round-end rule: connected, or disconnected but still within grace.</summary>
    public bool IsPresent => !HasLeft;
}

public sealed record GuessRecord(int Sequence, Guid GuesserId, Guid TargetId, string Guess, bool Correct, DateTimeOffset At);

/// <summary>A message in an empire's private chat. <see cref="EmpireId"/> is the emperor's player id.</summary>
public sealed record ChatMessage(Guid EmpireId, Guid SenderId, string Text, DateTimeOffset At);

public sealed record Round
{
    public required int Number { get; init; }

    /// <summary>Players taking part this round, in seat order.</summary>
    public required ImmutableArray<Guid> Participants { get; init; }

    /// <summary>Player id → the name as they typed it (or as auto-assigned).</summary>
    public ImmutableDictionary<Guid, string> Submissions { get; init; } = ImmutableDictionary<Guid, string>.Empty;

    public ImmutableHashSet<Guid> AutoAssigned { get; init; } = [];
    public ImmutableList<string> Decoys { get; init; } = [];

    /// <summary>Real names plus decoys, shuffled. Populated when submissions close.</summary>
    public ImmutableList<string> NameList { get; init; } = [];

    /// <summary>Player id → their emperor's id. Emperors map to themselves.</summary>
    public ImmutableDictionary<Guid, Guid> EmperorOf { get; init; } = ImmutableDictionary<Guid, Guid>.Empty;

    public Guid? CurrentTurn { get; init; }
    public DateTimeOffset? TurnDeadline { get; init; }
    public ImmutableList<GuessRecord> Log { get; init; } = [];
    public ImmutableList<ChatMessage> Chat { get; init; } = [];
    public ImmutableArray<Guid> Winners { get; init; } = [];
    public RoundEndReason? EndReason { get; init; }

    public bool IsEmperor(Guid playerId) => EmperorOf.TryGetValue(playerId, out var e) && e == playerId;

    public IEnumerable<Guid> Emperors => Participants.Where(IsEmperor);

    public int EmpireSize(Guid emperorId) => EmperorOf.Count(kv => kv.Value == emperorId);
}

public sealed record GameState
{
    public required string RoomCode { get; init; }
    public Phase Phase { get; init; } = Phase.Lobby;
    public GameSettings Settings { get; init; } = GameSettings.Default;
    public ImmutableList<Player> Players { get; init; } = [];
    public Guid? HostId { get; init; }
    public Round? Round { get; init; }
    public int RoundsPlayed { get; init; }

    /// <summary>Deadline for the current Submitting or Revealing phase, if timed.</summary>
    public DateTimeOffset? PhaseDeadline { get; init; }

    public int NextSeat { get; init; }
    public DateTimeOffset LastActivity { get; init; }

    public Player? FindPlayer(Guid id) => Players.FirstOrDefault(p => p.Id == id);
    public Player? FindByDevice(string deviceId) => Players.FirstOrDefault(p => p.DeviceId == deviceId);
    public bool IsRoundActive => Phase is Phase.Submitting or Phase.Revealing or Phase.Guessing;
}
