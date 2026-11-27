using Empire.Core;

namespace Empire.Tests.Core;

public class GuessingTests
{
    [Fact]
    public void Everyone_starts_as_an_emperor_of_one_and_a_random_connected_emperor_goes_first()
    {
        var firsts = new HashSet<int>();
        for (var seed = 0; seed < 30; seed++)
        {
            var f = new GameFixture(seed).WithPlayers(5).ToGuessing();
            Assert.Equal(5, f.Round.Emperors.Count());
            Assert.All(f.State.Players, p => Assert.Equal(1, f.Round.EmpireSize(p.Id)));
            firsts.Add(f.State.Players.First(p => p.Id == f.Round.CurrentTurn).Seat);
        }
        Assert.True(firsts.Count > 1, "first emperor should vary with randomness");
    }

    [Fact]
    public void First_turn_never_goes_to_a_disconnected_player()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var f = new GameFixture(seed).WithPlayers(4).StartAndSubmitAll();
            f.Ok(new Disconnect(f.Id(0)));
            f.Ok(new Disconnect(f.Id(1)));
            f.Clock.Advance(f.State.PhaseDeadline!.Value - f.Clock.UtcNow);
            f.Tick();
            Assert.Contains(f.Round.CurrentTurn!.Value, new[] { f.Id(2), f.Id(3) });
        }
    }

    [Fact]
    public void Correct_guess_absorbs_target_reveals_name_and_guesser_goes_again()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b) = (f.Id(0), f.Id(1));
        f.ForceTurn(a);
        f.Clock.AdvanceSeconds(40);
        f.Ok(new MakeGuess(a, b, " famous person b "));

        Assert.Equal(a, f.Round.EmperorOf[b]);
        Assert.Equal(a, f.Round.CurrentTurn);
        Assert.Equal(f.Clock.UtcNow.AddSeconds(60), f.Round.TurnDeadline); // timer restarts
        Assert.Equal("Famous Person B", f.ViewFor(f.Id(3)).Players.Single(p => p.Id == b).RevealedName);
        Assert.Contains(f.LastEvents, e => e is { Kind: GameEventKind.GuessMade, Correct: true });
    }

    [Fact]
    public void Wrong_guess_reveals_nothing_and_passes_turn_to_the_target()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, c) = (f.Id(0), f.Id(2));
        f.ForceTurn(a);
        f.Ok(new MakeGuess(a, c, "Famous Person B"));

        Assert.Equal(c, f.Round.EmperorOf[c]);
        Assert.Equal(c, f.Round.CurrentTurn);
        Assert.All(f.ViewFor(f.Id(3)).Players, p => Assert.Null(p.RevealedName));
        Assert.Contains(f.LastEvents, e => e is { Kind: GameEventKind.GuessMade, Correct: false, Text: "Famous Person B" });
    }

    [Fact]
    public void Guessing_a_decoy_counts_as_wrong()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b) = (f.Id(0), f.Id(1));
        f.ForceTurn(a);
        f.Ok(new MakeGuess(a, b, f.Round.Decoys[0]));
        Assert.False(f.Round.Log.Single().Correct);
        Assert.Equal(b, f.Round.CurrentTurn);
    }

    [Fact]
    public void Guessing_your_own_name_counts_as_wrong()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b) = (f.Id(0), f.Id(1));
        f.ForceTurn(a);
        f.Ok(new MakeGuess(a, b, f.NameOf(a)));
        Assert.False(f.Round.Log.Single().Correct);
        Assert.Equal(b, f.Round.CurrentTurn);
        Assert.Equal(a, f.Round.EmperorOf[a]);
    }

    [Fact]
    public void Guessing_an_already_revealed_subjects_name_counts_as_wrong()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.Correct(a, b);
        f.ForceTurn(c);
        f.Ok(new MakeGuess(c, a, f.NameOf(b)));
        Assert.False(f.Round.Log.Last().Correct);
    }

    [Fact]
    public void Only_the_current_emperor_may_guess()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.ForceTurn(a);
        f.Fail(new MakeGuess(b, c, "x x"), ErrorCode.NotYourTurn);
    }

    [Fact]
    public void Cannot_target_yourself_or_a_subject()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.Correct(a, b);
        f.Fail(new MakeGuess(a, a, "whatever"), ErrorCode.InvalidTarget);
        f.Fail(new MakeGuess(a, b, "whatever"), ErrorCode.InvalidTarget);
        f.ForceTurn(c);
        f.Fail(new MakeGuess(c, b, f.NameOf(b)), ErrorCode.InvalidTarget);
    }

    [Fact]
    public void Subjects_cannot_guess()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.Correct(a, b);
        f.ForceTurn(b); // even if somehow handed the turn, the target rules still hold
        f.Fail(new MakeGuess(a, c, "x x"), ErrorCode.NotYourTurn);
    }

    [Fact]
    public void Empty_guess_is_rejected()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        f.ForceTurn(f.Id(0));
        f.Fail(new MakeGuess(f.Id(0), f.Id(1), "  ?? "), ErrorCode.InvalidGuess);
    }

    [Fact]
    public void Absorbing_an_emperor_with_subjects_takes_the_whole_empire_and_its_chat()
    {
        var f = new GameFixture().WithPlayers(5).ToGuessing();
        var (a, b, c, d) = (f.Id(0), f.Id(1), f.Id(2), f.Id(3));
        f.Correct(b, c);
        f.Correct(b, d);
        f.Ok(new SendChat(c, "I think A is Famous Person A"));
        f.Ok(new SendChat(a, "a's private plan"));

        f.Correct(a, b);

        Assert.Equal(a, f.Round.EmperorOf[b]);
        Assert.Equal(a, f.Round.EmperorOf[c]);
        Assert.Equal(a, f.Round.EmperorOf[d]);
        Assert.Equal(4, f.Round.EmpireSize(a));
        Assert.All(new[] { a, b, c, d }, id => Assert.Equal(2, f.ViewFor(id).Chat.Count));
        Assert.Empty(f.ViewFor(f.Id(4)).Chat);
    }

    [Fact]
    public void Chat_is_private_to_the_empire()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.Correct(a, b);
        f.Ok(new SendChat(b, "psst"));
        Assert.Single(f.ViewFor(a).Chat);
        Assert.Single(f.ViewFor(b).Chat);
        Assert.Empty(f.ViewFor(c).Chat);
    }

    [Fact]
    public void Turn_timeout_passes_to_next_emperor_in_seat_order()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.Correct(a, b); // b is a subject now, so seat order after a skips b
        f.Clock.AdvanceSeconds(59);
        f.Tick();
        Assert.Equal(a, f.Round.CurrentTurn);
        f.Clock.AdvanceSeconds(1);
        f.Tick();
        Assert.Equal(c, f.Round.CurrentTurn);
        Assert.Contains(f.LastEvents, e => e is { Kind: GameEventKind.TurnTimedOut } && e.ActorId == a);
    }

    [Fact]
    public void Turn_timeout_wraps_around_seat_order()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        f.ForceTurn(f.Id(3));
        f.Clock.AdvanceSeconds(60);
        f.Tick();
        Assert.Equal(f.Id(0), f.Round.CurrentTurn);
    }

    [Fact]
    public void Turn_timer_off_means_no_deadline()
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { TurnTimerSeconds = null }).ToGuessing();
        Assert.Null(f.Round.TurnDeadline);
        var current = f.Round.CurrentTurn;
        f.Clock.AdvanceSeconds(10_000);
        f.Tick();
        Assert.Equal(current, f.Round.CurrentTurn);
    }

    [Fact]
    public void Final_two_emperors_correct_guess_ends_the_round_and_scores_the_winner()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c, d) = (f.Id(0), f.Id(1), f.Id(2), f.Id(3));
        f.Correct(a, b);
        f.Correct(c, d);
        Assert.Equal(2, f.Round.Emperors.Count());

        f.ForceTurn(c);
        f.Ok(new MakeGuess(c, a, "wrong guess"));
        Assert.Equal(a, f.Round.CurrentTurn);
        f.Ok(new MakeGuess(a, c, f.NameOf(c)));

        Assert.Equal(Phase.RoundOver, f.State.Phase);
        Assert.Equal(a, Assert.Single(f.Round.Winners));
        Assert.Equal(RoundEndReason.LastEmperorStanding, f.Round.EndReason);
        Assert.Equal(1, f.Get(a).Score);
        Assert.Equal(0, f.Get(c).Score);
        Assert.Null(f.Round.CurrentTurn);
        Assert.Equal(1, f.State.RoundsPlayed);
    }

    [Fact]
    public void Guesses_are_logged_in_order()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.ForceTurn(a);
        f.Ok(new MakeGuess(a, c, "nope"));
        f.Ok(new MakeGuess(c, b, f.NameOf(b)));
        Assert.Equal([1, 2], f.Round.Log.Select(g => g.Sequence));
        Assert.Equal((a, c, false), (f.Round.Log[0].GuesserId, f.Round.Log[0].TargetId, f.Round.Log[0].Correct));
        Assert.Equal((c, b, true), (f.Round.Log[1].GuesserId, f.Round.Log[1].TargetId, f.Round.Log[1].Correct));
    }

    [Fact]
    public void Second_round_keeps_players_and_running_scores()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        f.Correct(f.Id(0), f.Id(1));
        f.Correct(f.Id(0), f.Id(2));
        f.Correct(f.Id(0), f.Id(3));
        Assert.Equal(Phase.RoundOver, f.State.Phase);

        f.Fail(new MakeGuess(f.Id(0), f.Id(1), "x x"), ErrorCode.WrongPhase);
        f.Ok(new StartRound(f.Id(0)));
        Assert.Equal(Phase.Submitting, f.State.Phase);
        Assert.Equal(2, f.Round.Number);
        Assert.Empty(f.Round.Submissions);
        Assert.Equal(1, f.Get(f.Id(0)).Score);
    }
}
