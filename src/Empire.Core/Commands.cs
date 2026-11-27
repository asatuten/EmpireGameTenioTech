namespace Empire.Core;

public abstract record GameCommand;

/// <summary>Join with a new seat, or reclaim an existing seat held by the same device.</summary>
public sealed record JoinRoom(string DeviceId, string DisplayName) : GameCommand;

/// <summary>Reclaim an existing seat. Fails if the device has no seat.</summary>
public sealed record Reconnect(string DeviceId) : GameCommand;

public sealed record Disconnect(Guid PlayerId) : GameCommand;
public sealed record LeaveRoom(Guid PlayerId) : GameCommand;
public sealed record UpdateSettings(Guid PlayerId, GameSettings Settings) : GameCommand;
public sealed record StartRound(Guid PlayerId) : GameCommand;
public sealed record SubmitName(Guid PlayerId, string Name) : GameCommand;

/// <summary>Host closes submissions early (needed when the submission timer is off).</summary>
public sealed record CloseSubmissions(Guid PlayerId) : GameCommand;

public sealed record MakeGuess(Guid PlayerId, Guid TargetId, string Guess) : GameCommand;
public sealed record SendChat(Guid PlayerId, string Text) : GameCommand;

/// <summary>Advances timers: grace periods, phase deadlines and turn deadlines.</summary>
public sealed record Tick : GameCommand
{
    public static readonly Tick Instance = new();
}
