using System.Collections.Immutable;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.Tests.Core;

public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = start;
    public void Advance(TimeSpan by) => UtcNow += by;
    public void AdvanceSeconds(double s) => Advance(TimeSpan.FromSeconds(s));
}

public sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _r = new(seed);
    public int Next(int maxExclusive) => _r.Next(maxExclusive);
}

/// <summary>Drives a single room through the engine with a fake clock.</summary>
public sealed class GameFixture
{
    public static readonly IReadOnlyList<string> Pool = ["Decoy Alpha", "Decoy Bravo", "Decoy Charlie", "Decoy Delta", "Decoy Echo", "Decoy Foxtrot", "Decoy Golf", "Decoy Hotel"];

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
    public GameEngine Engine { get; }
    public GameState State { get; set; } = null!;
    public List<GameEvent> LastEvents { get; } = [];

    public GameFixture(int seed = 42, IReadOnlyList<string>? pool = null) => Engine = new GameEngine(Clock, new SeededRandom(seed), pool ?? Pool);

    public Guid Id(int index) => State.Players.OrderBy(p => p.Seat).ElementAt(index).Id;
    public Player P(int index) => State.Players.OrderBy(p => p.Seat).ElementAt(index);
    public Player Get(Guid id) => State.FindPlayer(id)!;
    public Round Round => State.Round!;
    public static string Device(int i) => $"device-{i}";

    public GameFixture WithPlayers(int count, GameSettings? settings = null)
    {
        State = Engine.CreateRoom("ABCDE", Device(0), "Player0").State;
        for (var i = 1; i < count; i++) Ok(new JoinRoom(Device(i), $"Player{i}"));
        if (settings is not null) Ok(new UpdateSettings(Id(0), settings));
        return this;
    }

    public CommandResult Run(GameCommand cmd)
    {
        var result = Engine.Execute(State, cmd);
        State = result.State;
        LastEvents.Clear();
        LastEvents.AddRange(result.Events);
        return result;
    }

    public CommandResult Ok(GameCommand cmd)
    {
        var result = Run(cmd);
        Assert.True(result.IsSuccess, $"{cmd} failed: {result.Error}");
        return result;
    }

    public CommandError Fail(GameCommand cmd, ErrorCode expected)
    {
        var before = State;
        var result = Run(cmd);
        Assert.False(result.IsSuccess, $"{cmd} should have failed with {expected}.");
        Assert.Equal(expected, result.Error!.Code);
        Assert.Same(before, result.State);
        return result.Error;
    }

    public void Tick() => Ok(Tick_);
    private static readonly Tick Tick_ = Empire.Core.Tick.Instance;

    public static string NameFor(int i) => $"Famous Person {(char)('A' + i)}";

    /// <summary>Starts a round and has every player submit <see cref="NameFor"/>.</summary>
    public GameFixture StartAndSubmitAll()
    {
        Ok(new StartRound(State.HostId!.Value));
        for (var i = 0; i < State.Players.Count; i++) Ok(new SubmitName(Id(i), NameFor(i)));
        return this;
    }

    public GameFixture ToGuessing()
    {
        StartAndSubmitAll();
        if (State.Phase == Phase.Revealing)
        {
            Clock.Advance(State.PhaseDeadline!.Value - Clock.UtcNow);
            Tick();
        }
        Assert.Equal(Phase.Guessing, State.Phase);
        return this;
    }

    /// <summary>Test-only: hand the turn to a specific player.</summary>
    public void ForceTurn(Guid id) =>
        State = State with { Round = Round with { CurrentTurn = id, TurnDeadline = State.Settings.TurnTimerSeconds is { } s ? Clock.UtcNow.AddSeconds(s) : null } };

    public string NameOf(Guid id) => Round.Submissions[id];

    public void Correct(Guid guesser, Guid target) { ForceTurn(guesser); Ok(new MakeGuess(guesser, target, NameOf(target))); }

    public PlayerView ViewFor(Guid id) => Projection.For(State, id, Clock.UtcNow);
}

public static class Ext
{
    public static ImmutableArray<Guid> EmperorsList(this Round r) => [.. r.Emperors];
}
