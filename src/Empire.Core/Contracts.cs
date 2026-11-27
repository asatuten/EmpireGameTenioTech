namespace Empire.Core.Contracts;

/// <summary>
/// Everything one specific player is allowed to know. Built server-side per player by <see cref="Projection"/>;
/// never contains another player's unrevealed name, decoy identities, or the name list outside the reveal window.
/// </summary>
public sealed record PlayerView
{
    public required string RoomCode { get; init; }
    public required Phase Phase { get; init; }
    public required Guid YouId { get; init; }
    public Guid? HostId { get; init; }
    public required GameSettings Settings { get; init; }
    public required IReadOnlyList<PlayerDto> Players { get; init; }
    public int RoundNumber { get; init; }

    /// <summary>The viewer's own submission (or auto-assigned name). Null until they have one.</summary>
    public string? YourName { get; init; }

    /// <summary>True when the viewer's name was auto-assigned because they didn't submit in time.</summary>
    public bool YourNameWasAutoAssigned { get; init; }

    public int SubmittedCount { get; init; }
    public int ParticipantCount { get; init; }

    /// <summary>The shuffled list of real and decoy names, only while the reveal window is open.</summary>
    public IReadOnlyList<string>? NameList { get; init; }

    public DateTimeOffset? PhaseDeadline { get; init; }
    public Guid? CurrentTurnId { get; init; }
    public DateTimeOffset? TurnDeadline { get; init; }
    public IReadOnlyList<GuessDto> Log { get; init; } = [];

    /// <summary>The viewer's own empire chat only.</summary>
    public IReadOnlyList<ChatDto> Chat { get; init; } = [];

    /// <summary>Full reveal. Only at RoundOver.</summary>
    public RoundResultDto? Result { get; init; }

    public required DateTimeOffset ServerTime { get; init; }
}

public sealed record PlayerDto(
    Guid Id,
    string DisplayName,
    int Seat,
    bool IsConnected,
    bool HasLeft,
    bool IsHost,
    int Score,
    bool InRound,
    bool HasSubmitted,
    Guid? EmperorId,
    int EmpireSize,
    /// <summary>Only set once the player has been absorbed (their name is public) or at RoundOver.</summary>
    string? RevealedName);

public sealed record GuessDto(int Sequence, Guid GuesserId, Guid TargetId, string Guess, bool Correct, DateTimeOffset At);

public sealed record ChatDto(Guid SenderId, string Text, DateTimeOffset At);

public sealed record RoundResultDto(
    int RoundNumber,
    IReadOnlyList<RevealEntryDto> Entries,
    IReadOnlyList<Guid> WinnerIds,
    RoundEndReason Reason);

public sealed record RevealEntryDto(string Name, Guid? SubmitterId, string? SubmitterName, bool IsDecoy, bool WasAutoAssigned);

/// <summary>Pushed to each client after every state change: their own projection plus the public events.</summary>
public sealed record GameUpdate(PlayerView View, IReadOnlyList<GameEvent> Events);

public sealed record HubResult(bool Ok, ErrorCode Error = ErrorCode.None, string? Message = null, string? RoomCode = null)
{
    public static HubResult Success(string? roomCode = null) => new(true, RoomCode: roomCode);
    public static HubResult Fail(ErrorCode code, string message) => new(false, code, message);
}

/// <summary>Strongly-typed SignalR contract shared by server and client.</summary>
public static class HubMethods
{
    public const string Path = "/hubs/game";

    // client → server
    public const string CreateRoom = nameof(CreateRoom);
    public const string JoinRoom = nameof(JoinRoom);
    public const string Rejoin = nameof(Rejoin);
    public const string LeaveRoom = nameof(LeaveRoom);
    public const string UpdateSettings = nameof(UpdateSettings);
    public const string StartRound = nameof(StartRound);
    public const string SubmitName = nameof(SubmitName);
    public const string CloseSubmissions = nameof(CloseSubmissions);
    public const string MakeGuess = nameof(MakeGuess);
    public const string SendChat = nameof(SendChat);

    // server → client
    public const string Update = nameof(Update);
    public const string RoomClosed = nameof(RoomClosed);
}
