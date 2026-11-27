using System.Collections.Immutable;

namespace Empire.Core;

/// <summary>
/// Pure rules engine: (state, command) → (state, events). All time and randomness come from the injected sources.
/// </summary>
public sealed class GameEngine
{
    public const int MinPlayers = 4;
    public const int MaxPlayers = 12;
    public const int MinNameLength = 2;
    public const int MaxNameLength = 30;
    public const int MaxDisplayNameLength = 20;
    public const int MaxGuessLength = 60;
    public const int MaxChatLength = 300;
    public const int MaxChatMessagesPerRound = 500;
    public static readonly TimeSpan DisconnectGrace = TimeSpan.FromSeconds(60);

    private readonly IClock _clock;
    private readonly IRandomSource _random;
    private readonly IReadOnlyList<string> _decoyPool;

    public GameEngine(IClock clock, IRandomSource random, IReadOnlyList<string>? decoyPool = null)
    {
        _clock = clock;
        _random = random;
        _decoyPool = decoyPool ?? DecoyNames.All;
    }

    public CommandResult CreateRoom(string roomCode, string deviceId, string displayName)
    {
        var empty = new GameState { RoomCode = roomCode, LastActivity = _clock.UtcNow };
        return Execute(empty, new JoinRoom(deviceId, displayName));
    }

    public CommandResult Execute(GameState state, GameCommand command)
    {
        var ctx = new Ctx(state, _clock.UtcNow);
        var error = command switch
        {
            JoinRoom c => Join(ctx, c),
            Reconnect c => Reconnect(ctx, c),
            Disconnect c => Disconnect(ctx, c),
            LeaveRoom c => Leave(ctx, c),
            UpdateSettings c => UpdateSettings(ctx, c),
            StartRound c => StartRound(ctx, c),
            SubmitName c => Submit(ctx, c),
            CloseSubmissions c => CloseSubmissions(ctx, c),
            MakeGuess c => Guess(ctx, c),
            SendChat c => Chat(ctx, c),
            Tick => TickTimers(ctx),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown command."),
        };

        if (error is not null) return new CommandResult(state, [], error);

        var next = ctx.State;
        if (command is not Tick && !ReferenceEquals(next, state)) next = next with { LastActivity = ctx.Now };
        return new CommandResult(next, ctx.Events.ToImmutable());
    }

    private sealed class Ctx(GameState state, DateTimeOffset now)
    {
        public GameState State = state;
        public readonly DateTimeOffset Now = now;
        public readonly ImmutableList<GameEvent>.Builder Events = ImmutableList.CreateBuilder<GameEvent>();
        public Round Round => State.Round ?? throw new InvalidOperationException("No active round.");
        public void Emit(GameEvent e) => Events.Add(e);
        public void SetRound(Round r) => State = State with { Round = r };

        public void UpdatePlayer(Guid id, Func<Player, Player> update)
        {
            var p = State.FindPlayer(id) ?? throw new InvalidOperationException($"Unknown player {id}.");
            State = State with { Players = State.Players.Replace(p, update(p)) };
        }
    }

    private static CommandError Err(ErrorCode code, string message) => new(code, message);

    // ---------------------------------------------------------------- Lobby / membership

    private static CommandError? Join(Ctx ctx, JoinRoom c)
    {
        if (ctx.State.FindByDevice(c.DeviceId) is not null) return Reconnect(ctx, new Reconnect(c.DeviceId));

        var name = (c.DisplayName ?? "").Trim();
        if (name.Length is 0 or > MaxDisplayNameLength || NameNormalizer.Normalize(name).Length == 0)
            return Err(ErrorCode.InvalidDisplayName, $"Display name must be 1 to {MaxDisplayNameLength} characters.");
        if (string.IsNullOrWhiteSpace(c.DeviceId)) return Err(ErrorCode.UnknownPlayer, "Missing device id.");
        if (ctx.State.IsRoundActive) return Err(ErrorCode.RoundInProgress, "A round is in progress. Join when it ends.");

        var active = ctx.State.Players.Where(p => !p.HasLeft).ToList();
        if (active.Count >= MaxPlayers) return Err(ErrorCode.RoomFull, "This room is full.");
        if (active.Any(p => NameNormalizer.AreEquivalent(p.DisplayName, name)))
            return Err(ErrorCode.DisplayNameTaken, "Someone in this room already has that name.");

        var player = new Player
        {
            Id = Guid.NewGuid(),
            DeviceId = c.DeviceId,
            DisplayName = name,
            Seat = ctx.State.NextSeat,
        };
        ctx.State = ctx.State with
        {
            Players = ctx.State.Players.Add(player),
            NextSeat = ctx.State.NextSeat + 1,
        };
        ctx.Emit(new GameEvent(GameEventKind.PlayerJoined, player.Id));
        if (ctx.State.HostId is null) SetHost(ctx, player.Id);
        return null;
    }

    private static CommandError? Reconnect(Ctx ctx, Reconnect c)
    {
        var player = ctx.State.FindByDevice(c.DeviceId);
        if (player is null) return Err(ErrorCode.UnknownPlayer, "You are not in this room.");

        ctx.UpdatePlayer(player.Id, p => p with { IsConnected = true, DisconnectedAt = null, HasLeft = false });
        if (!player.IsConnected || player.HasLeft) ctx.Emit(new GameEvent(GameEventKind.PlayerReconnected, player.Id));
        if (ctx.State.HostId is null) SetHost(ctx, player.Id);

        if (ctx.State.Phase == Phase.Guessing && ctx.Round.CurrentTurn is null && ctx.Round.IsEmperor(player.Id))
            SetTurn(ctx, player.Id);
        return null;
    }

    private static CommandError? Disconnect(Ctx ctx, Disconnect c)
    {
        var player = ctx.State.FindPlayer(c.PlayerId);
        if (player is null) return Err(ErrorCode.UnknownPlayer, "Unknown player.");
        if (!player.IsConnected) return null;

        ctx.UpdatePlayer(player.Id, p => p with { IsConnected = false, DisconnectedAt = ctx.Now });
        ctx.Emit(new GameEvent(GameEventKind.PlayerDisconnected, player.Id));

        if (ctx.State.Phase == Phase.Guessing && ctx.Round.CurrentTurn == player.Id)
            SetTurn(ctx, NextConnectedEmperorAfter(ctx.State, player.Id));
        return null;
    }

    private static CommandError? Leave(Ctx ctx, LeaveRoom c)
    {
        var player = ctx.State.FindPlayer(c.PlayerId);
        if (player is null) return Err(ErrorCode.UnknownPlayer, "Unknown player.");
        MarkGone(ctx, player.Id, explicitLeave: true);
        CheckRoundEnd(ctx);
        return null;
    }

    /// <summary>Handles an explicit leave or an expired disconnect grace period.</summary>
    private static void MarkGone(Ctx ctx, Guid playerId, bool explicitLeave)
    {
        var wasCurrentTurn = ctx.State.Phase == Phase.Guessing && ctx.Round.CurrentTurn == playerId;

        if (ctx.State.Phase != Phase.Lobby)
        {
            // Mid-round the seat stays: the player can still be guessed and absorbed.
            // At RoundOver the seat stays too so the results still show them; StartRound prunes it.
            ctx.UpdatePlayer(playerId, p => p with
            {
                IsConnected = false,
                HasLeft = true,
                DisconnectedAt = p.DisconnectedAt ?? ctx.Now,
            });
        }
        else
        {
            ctx.State = ctx.State with { Players = ctx.State.Players.RemoveAll(p => p.Id == playerId) };
        }

        ctx.Emit(new GameEvent(GameEventKind.PlayerLeft, playerId, Text: explicitLeave ? null : "timeout"));
        if (ctx.State.HostId == playerId) SetHost(ctx, PickNewHost(ctx.State));
        if (wasCurrentTurn) SetTurn(ctx, NextConnectedEmperorAfter(ctx.State, playerId));
    }

    /// <summary>Longest-connected = earliest seat among connected players; falls back to anyone still present.</summary>
    private static Guid? PickNewHost(GameState s) =>
        (s.Players.Where(p => p.IsConnected && !p.HasLeft).MinBy(p => p.Seat)
         ?? s.Players.Where(p => !p.HasLeft).MinBy(p => p.Seat))?.Id;

    private static void SetHost(Ctx ctx, Guid? hostId)
    {
        if (ctx.State.HostId == hostId) return;
        ctx.State = ctx.State with { HostId = hostId };
        ctx.Emit(new GameEvent(GameEventKind.HostChanged, hostId));
    }

    private static CommandError? RequireHost(Ctx ctx, Guid playerId)
    {
        if (ctx.State.FindPlayer(playerId) is null) return Err(ErrorCode.UnknownPlayer, "Unknown player.");
        return ctx.State.HostId == playerId ? null : Err(ErrorCode.NotHost, "Only the host can do that.");
    }

    private static CommandError? UpdateSettings(Ctx ctx, UpdateSettings c)
    {
        if (RequireHost(ctx, c.PlayerId) is { } e) return e;
        if (ctx.State.Phase is not (Phase.Lobby or Phase.RoundOver))
            return Err(ErrorCode.WrongPhase, "Settings can only be changed between rounds.");
        var settings = c.Settings.Sanitized();
        if (settings.Validate() is { } problem) return Err(ErrorCode.InvalidSettings, problem);

        ctx.State = ctx.State with { Settings = settings };
        ctx.Emit(new GameEvent(GameEventKind.SettingsChanged, c.PlayerId));
        return null;
    }

    // ---------------------------------------------------------------- Submitting

    private CommandError? StartRound(Ctx ctx, StartRound c)
    {
        if (RequireHost(ctx, c.PlayerId) is { } e) return e;
        if (ctx.State.Phase is not (Phase.Lobby or Phase.RoundOver))
            return Err(ErrorCode.WrongPhase, "A round is already in progress.");

        var players = ctx.State.Players.RemoveAll(p => p.HasLeft);
        if (players.Count < MinPlayers)
            return Err(ErrorCode.NotEnoughPlayers, $"You need at least {MinPlayers} players to start.");
        if (players.Count > MaxPlayers)
            return Err(ErrorCode.RoomFull, $"At most {MaxPlayers} players can play.");

        var round = new Round
        {
            Number = ctx.State.RoundsPlayed + 1,
            Participants = [.. players.OrderBy(p => p.Seat).Select(p => p.Id)],
        };
        ctx.State = ctx.State with
        {
            Players = players,
            Round = round,
            Phase = Phase.Submitting,
            PhaseDeadline = ctx.State.Settings.SubmissionTimerSeconds is { } secs ? ctx.Now.AddSeconds(secs) : null,
        };
        ctx.Emit(new GameEvent(GameEventKind.PhaseChanged, Phase: Phase.Submitting));
        return null;
    }

    private CommandError? Submit(Ctx ctx, SubmitName c)
    {
        if (ctx.State.Phase != Phase.Submitting) return Err(ErrorCode.WrongPhase, "Submissions are closed.");
        var round = ctx.Round;
        if (!round.Participants.Contains(c.PlayerId)) return Err(ErrorCode.NotParticipant, "You are not in this round.");
        if (round.Submissions.ContainsKey(c.PlayerId)) return Err(ErrorCode.AlreadySubmitted, "You already submitted a name.");

        var name = (c.Name ?? "").Trim();
        var normalized = NameNormalizer.Normalize(name);
        if (name.Length is < MinNameLength or > MaxNameLength || normalized.Length == 0)
            return Err(ErrorCode.InvalidName, $"Names must be {MinNameLength} to {MaxNameLength} characters.");
        if (round.Submissions.Values.Any(v => NameNormalizer.Normalize(v) == normalized))
            return Err(ErrorCode.NameTaken, "That name is taken, pick another.");

        ctx.SetRound(round with { Submissions = round.Submissions.Add(c.PlayerId, name) });
        ctx.Emit(new GameEvent(GameEventKind.NameSubmitted, c.PlayerId));

        if (ctx.Round.Submissions.Count == ctx.Round.Participants.Length) FinishSubmissions(ctx);
        return null;
    }

    private CommandError? CloseSubmissions(Ctx ctx, CloseSubmissions c)
    {
        if (RequireHost(ctx, c.PlayerId) is { } e) return e;
        if (ctx.State.Phase != Phase.Submitting) return Err(ErrorCode.WrongPhase, "Submissions are not open.");
        FinishSubmissions(ctx);
        return null;
    }

    private void FinishSubmissions(Ctx ctx)
    {
        var round = ctx.Round;
        var taken = round.Submissions.Values.Select(NameNormalizer.Normalize).ToHashSet();
        var submissions = round.Submissions;
        var auto = round.AutoAssigned;

        foreach (var pid in round.Participants.Where(p => !round.Submissions.ContainsKey(p)))
        {
            submissions = submissions.Add(pid, DrawFromPool(taken));
            auto = auto.Add(pid);
        }

        var decoys = ImmutableList.CreateBuilder<string>();
        for (var i = 0; i < ctx.State.Settings.DecoyCount; i++) decoys.Add(DrawFromPool(taken));

        round = round with
        {
            Submissions = submissions,
            AutoAssigned = auto,
            Decoys = decoys.ToImmutable(),
            NameList = [.. _random.Shuffle(submissions.Values.Concat(decoys))],
        };
        ctx.SetRound(round);

        var revealFor = ctx.State.Settings.RevealDuration(round.NameList.Count);
        if (revealFor is null)
        {
            BeginGuessing(ctx);
        }
        else
        {
            ctx.State = ctx.State with { Phase = Phase.Revealing, PhaseDeadline = ctx.Now + revealFor.Value };
            ctx.Emit(new GameEvent(GameEventKind.PhaseChanged, Phase: Phase.Revealing));
        }
    }

    private string DrawFromPool(HashSet<string> takenNormalized)
    {
        var candidates = _decoyPool.Where(n => !takenNormalized.Contains(NameNormalizer.Normalize(n))).ToList();
        string pick;
        if (candidates.Count > 0)
        {
            pick = _random.Pick(candidates);
        }
        else
        {
            var i = 1;
            do pick = $"Mystery Monarch {i++}"; while (takenNormalized.Contains(NameNormalizer.Normalize(pick)));
        }
        takenNormalized.Add(NameNormalizer.Normalize(pick));
        return pick;
    }

    // ---------------------------------------------------------------- Guessing

    private void BeginGuessing(Ctx ctx)
    {
        var round = ctx.Round;
        round = round with { EmperorOf = round.Participants.ToImmutableDictionary(p => p, p => p) };
        ctx.SetRound(round);
        ctx.State = ctx.State with { Phase = Phase.Guessing, PhaseDeadline = null };
        ctx.Emit(new GameEvent(GameEventKind.PhaseChanged, Phase: Phase.Guessing));

        var connected = round.Participants.Where(id => ctx.State.FindPlayer(id) is { IsConnected: true }).ToList();
        SetTurn(ctx, connected.Count > 0 ? _random.Pick(connected) : null);
        CheckRoundEnd(ctx);
    }

    private static void SetTurn(Ctx ctx, Guid? playerId)
    {
        var round = ctx.Round;
        var deadline = playerId is not null && ctx.State.Settings.TurnTimerSeconds is { } secs ? ctx.Now.AddSeconds(secs) : (DateTimeOffset?)null;
        ctx.SetRound(round with { CurrentTurn = playerId, TurnDeadline = deadline });
        ctx.Emit(new GameEvent(GameEventKind.TurnChanged, playerId));
    }

    /// <summary>
    /// The next emperor in seat order after <paramref name="fromId"/> (wrapping, <paramref name="fromId"/> itself last)
    /// whose client is connected. Null if no emperor is connected.
    /// </summary>
    public static Guid? NextConnectedEmperorAfter(GameState s, Guid fromId)
    {
        var round = s.Round!;
        var order = round.Participants;
        var start = order.IndexOf(fromId);
        for (var step = 1; step <= order.Length; step++)
        {
            var id = order[(start + step) % order.Length];
            if (round.IsEmperor(id) && s.FindPlayer(id) is { IsConnected: true }) return id;
        }
        return null;
    }

    private static CommandError? Guess(Ctx ctx, MakeGuess c)
    {
        if (ctx.State.Phase != Phase.Guessing) return Err(ErrorCode.WrongPhase, "It is not the guessing phase.");
        var round = ctx.Round;
        if (round.CurrentTurn != c.PlayerId) return Err(ErrorCode.NotYourTurn, "It is not your turn.");
        if (c.TargetId == c.PlayerId || !round.IsEmperor(c.TargetId))
            return Err(ErrorCode.InvalidTarget, "You can only guess another emperor.");

        var guess = (c.Guess ?? "").Trim();
        if (guess.Length is 0 or > MaxGuessLength || NameNormalizer.Normalize(guess).Length == 0)
            return Err(ErrorCode.InvalidGuess, "Enter a name to guess.");

        var correct = NameNormalizer.AreEquivalent(guess, round.Submissions[c.TargetId]);
        var record = new GuessRecord(round.Log.Count + 1, c.PlayerId, c.TargetId, guess, correct, ctx.Now);
        round = round with { Log = round.Log.Add(record) };
        ctx.SetRound(round);
        ctx.Emit(new GameEvent(GameEventKind.GuessMade, c.PlayerId, c.TargetId, guess, correct));

        if (correct)
        {
            var emperorOf = round.EmperorOf;
            foreach (var (member, emperor) in round.EmperorOf)
                if (emperor == c.TargetId) emperorOf = emperorOf.SetItem(member, c.PlayerId);

            ctx.SetRound(round with
            {
                EmperorOf = emperorOf,
                Chat = round.Chat.ConvertAll(m => m.EmpireId == c.TargetId ? m with { EmpireId = c.PlayerId } : m),
            });

            if (ctx.Round.Emperors.Count() == 1)
            {
                EndRound(ctx, [c.PlayerId], RoundEndReason.LastEmperorStanding);
                return null;
            }
            SetTurn(ctx, c.PlayerId); // guesser goes again; turn timer restarts
        }
        else
        {
            var target = ctx.State.FindPlayer(c.TargetId)!;
            SetTurn(ctx, target.IsConnected ? target.Id : NextConnectedEmperorAfter(ctx.State, target.Id));
        }

        CheckRoundEnd(ctx);
        return null;
    }

    private static CommandError? Chat(Ctx ctx, SendChat c)
    {
        if (ctx.State.Phase != Phase.Guessing) return Err(ErrorCode.WrongPhase, "Empire chat is only open while guessing.");
        var round = ctx.Round;
        if (!round.EmperorOf.TryGetValue(c.PlayerId, out var empire)) return Err(ErrorCode.NotInEmpire, "You are not in an empire.");
        var text = (c.Text ?? "").Trim();
        if (text.Length is 0 or > MaxChatLength) return Err(ErrorCode.InvalidMessage, $"Messages must be 1 to {MaxChatLength} characters.");

        var chat = round.Chat.Add(new ChatMessage(empire, c.PlayerId, text, ctx.Now));
        if (chat.Count > MaxChatMessagesPerRound) chat = chat.RemoveAt(0);
        ctx.SetRound(round with { Chat = chat });
        return null;
    }

    // ---------------------------------------------------------------- Timers and round end

    private CommandError? TickTimers(Ctx ctx)
    {
        foreach (var p in ctx.State.Players.Where(p => !p.IsConnected && !p.HasLeft && p.DisconnectedAt is { } at && ctx.Now - at >= DisconnectGrace).ToList())
            MarkGone(ctx, p.Id, explicitLeave: false);

        switch (ctx.State.Phase)
        {
            case Phase.Submitting when ctx.State.PhaseDeadline <= ctx.Now:
                FinishSubmissions(ctx);
                break;
            case Phase.Revealing when ctx.State.PhaseDeadline <= ctx.Now:
                BeginGuessing(ctx);
                break;
            case Phase.Guessing when ctx.Round is { CurrentTurn: { } current, TurnDeadline: { } deadline } && deadline <= ctx.Now:
                ctx.Emit(new GameEvent(GameEventKind.TurnTimedOut, current));
                SetTurn(ctx, NextConnectedEmperorAfter(ctx.State, current));
                break;
        }

        CheckRoundEnd(ctx);
        return null;
    }

    private static void CheckRoundEnd(Ctx ctx)
    {
        if (ctx.State.Phase != Phase.Guessing) return;
        var round = ctx.Round;
        var emperors = round.Emperors.ToList();

        if (emperors.Count <= 1)
        {
            EndRound(ctx, [.. emperors], RoundEndReason.LastEmperorStanding);
            return;
        }

        var present = emperors.Count(id => ctx.State.FindPlayer(id) is { IsPresent: true });
        if (present < 2)
        {
            var largest = emperors.Max(round.EmpireSize);
            EndRound(ctx, [.. emperors.Where(id => round.EmpireSize(id) == largest)], RoundEndReason.NotEnoughConnectedEmperors);
        }
    }

    private static void EndRound(Ctx ctx, ImmutableArray<Guid> winners, RoundEndReason reason)
    {
        var players = ctx.State.Players.ConvertAll(p => winners.Contains(p.Id) ? p with { Score = p.Score + 1 } : p);
        ctx.State = ctx.State with
        {
            Players = players,
            Phase = Phase.RoundOver,
            PhaseDeadline = null,
            RoundsPlayed = ctx.State.RoundsPlayed + 1,
            Round = ctx.Round with { CurrentTurn = null, TurnDeadline = null, Winners = winners, EndReason = reason },
        };
        ctx.Emit(new GameEvent(GameEventKind.PhaseChanged, Phase: Phase.RoundOver));
        ctx.Emit(new GameEvent(GameEventKind.RoundEnded, winners.FirstOrDefault()));
    }
}
