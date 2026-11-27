using System.Collections.Immutable;

namespace Empire.Core;

public enum GameEventKind
{
    PlayerJoined,
    PlayerReconnected,
    PlayerDisconnected,
    PlayerLeft,
    HostChanged,
    SettingsChanged,
    PhaseChanged,
    NameSubmitted,
    GuessMade,
    TurnChanged,
    TurnTimedOut,
    RoundEnded,
}

/// <summary>
/// A public event. Every field must be safe to broadcast to every player in the room:
/// <see cref="Text"/> is only ever a guess as typed by the guesser, which the rules make public.
/// </summary>
public sealed record GameEvent(
    GameEventKind Kind,
    Guid? ActorId = null,
    Guid? TargetId = null,
    string? Text = null,
    bool? Correct = null,
    Phase? Phase = null);

public enum ErrorCode
{
    None,
    UnknownPlayer,
    NotHost,
    WrongPhase,
    InvalidDisplayName,
    DisplayNameTaken,
    RoomFull,
    RoundInProgress,
    NotEnoughPlayers,
    InvalidSettings,
    NotParticipant,
    AlreadySubmitted,
    InvalidName,
    NameTaken,
    NotYourTurn,
    InvalidTarget,
    InvalidGuess,
    InvalidMessage,
    NotInEmpire,
    RoomNotFound,
}

public sealed record CommandError(ErrorCode Code, string Message);

public sealed record CommandResult(GameState State, ImmutableList<GameEvent> Events, CommandError? Error = null)
{
    public bool IsSuccess => Error is null;
}
