using Empire.Core;

namespace Empire.Tests.Core;

public class DisconnectTests
{
    [Fact]
    public void Disconnected_emperor_is_skipped_on_timeout()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c) = (f.Id(0), f.Id(1), f.Id(2));
        f.ForceTurn(a);
        f.Ok(new Disconnect(b));
        f.Clock.AdvanceSeconds(60);
        f.Tick();
        Assert.Equal(c, f.Round.CurrentTurn);
    }

    [Fact]
    public void Disconnecting_on_your_turn_passes_the_turn_immediately()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b) = (f.Id(0), f.Id(1));
        f.ForceTurn(a);
        f.Ok(new Disconnect(a));
        Assert.Equal(b, f.Round.CurrentTurn);
    }

    [Fact]
    public void Wrong_guess_against_disconnected_target_passes_to_next_connected_emperor_after_target()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c, d) = (f.Id(0), f.Id(1), f.Id(2), f.Id(3));
        f.Ok(new Disconnect(c));
        f.ForceTurn(a);
        f.Ok(new MakeGuess(a, c, "wrong name"));
        Assert.Equal(d, f.Round.CurrentTurn);
        _ = b;
    }

    [Fact]
    public void Disconnected_emperor_can_still_be_guessed_and_absorbed()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b) = (f.Id(0), f.Id(1));
        f.Ok(new Disconnect(b));
        f.Clock.AdvanceSeconds(120); // even past grace, the seat stays mid-round
        f.Tick();
        Assert.NotNull(f.State.FindPlayer(b));
        f.Correct(a, b);
        Assert.Equal(a, f.Round.EmperorOf[b]);
    }

    [Fact]
    public void Brief_disconnect_does_not_end_the_round()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c, d) = (f.Id(0), f.Id(1), f.Id(2), f.Id(3));
        f.Correct(a, b);
        f.Correct(a, c); // two emperors left: a and d
        f.Ok(new Disconnect(d));
        f.Clock.AdvanceSeconds(30);
        f.Tick();
        Assert.Equal(Phase.Guessing, f.State.Phase);
        f.Ok(new Reconnect(GameFixture.Device(3)));
        f.Clock.AdvanceSeconds(60);
        f.Tick();
        Assert.Equal(Phase.Guessing, f.State.Phase);
    }

    [Fact]
    public void Fewer_than_two_present_emperors_ends_round_and_largest_empire_wins()
    {
        var f = new GameFixture().WithPlayers(5).ToGuessing();
        var (a, b, c, d, e) = (f.Id(0), f.Id(1), f.Id(2), f.Id(3), f.Id(4));
        f.Correct(d, a);
        f.Correct(d, b); // d: 3, c: 1, e: 1
        f.Ok(new Disconnect(c));
        f.Ok(new Disconnect(e));
        f.Clock.AdvanceSeconds(59);
        f.Tick();
        Assert.Equal(Phase.Guessing, f.State.Phase);

        f.Ok(new Disconnect(d));
        f.Clock.AdvanceSeconds(1); // c and e expire; only d (within grace) remains present
        f.Tick();
        Assert.Equal(Phase.RoundOver, f.State.Phase);
        Assert.Equal(RoundEndReason.NotEnoughConnectedEmperors, f.Round.EndReason);
        Assert.Equal(d, Assert.Single(f.Round.Winners));
        Assert.Equal(1, f.Get(d).Score);
    }

    [Fact]
    public void Tie_for_largest_empire_scores_every_tied_emperor()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b, c, d) = (f.Id(0), f.Id(1), f.Id(2), f.Id(3));
        f.Correct(a, b);
        f.Correct(c, d); // a: 2, c: 2
        f.Ok(new LeaveRoom(c));
        Assert.Equal(Phase.RoundOver, f.State.Phase);
        Assert.Equal(new[] { a, c }.Order(), f.Round.Winners.Order());
        Assert.Equal(1, f.Get(a).Score);
        Assert.Equal(1, f.Get(c).Score);
    }

    [Fact]
    public void Leaving_mid_round_keeps_the_seat_and_passes_host()
    {
        var f = new GameFixture().WithPlayers(5).ToGuessing();
        var host = f.Id(0);
        f.Ok(new LeaveRoom(host));
        Assert.NotNull(f.State.FindPlayer(host));
        Assert.True(f.Get(host).HasLeft);
        Assert.Equal(f.Id(1), f.State.HostId);
        Assert.Equal(Phase.Guessing, f.State.Phase);
    }

    [Fact]
    public void Left_players_are_pruned_when_next_round_starts()
    {
        var f = new GameFixture().WithPlayers(5).ToGuessing();
        var leaver = f.Id(4);
        f.Ok(new LeaveRoom(leaver));
        var a = f.Id(0);
        foreach (var t in new[] { f.Id(1), f.Id(2), f.Id(3) }) f.Correct(a, t);
        // Only a and the absent leaver remain as emperors, so the round ends with a's larger empire winning.
        Assert.Equal(Phase.RoundOver, f.State.Phase);
        Assert.Equal(RoundEndReason.NotEnoughConnectedEmperors, f.Round.EndReason);
        Assert.Equal(a, Assert.Single(f.Round.Winners));
        Assert.NotNull(f.State.FindPlayer(leaver)); // still shown in results

        f.Ok(new StartRound(f.State.HostId!.Value));
        Assert.Null(f.State.FindPlayer(leaver));
        Assert.Equal(4, f.Round.Participants.Length);
    }

    [Fact]
    public void Reconnecting_when_nobody_has_the_turn_gives_it_to_the_returning_emperor()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        foreach (var i in Enumerable.Range(0, 4)) f.Ok(new Disconnect(f.Id(i)));
        Assert.Null(f.Round.CurrentTurn);
        f.Ok(new Reconnect(GameFixture.Device(2)));
        Assert.Equal(f.Id(2), f.Round.CurrentTurn);
    }

    [Fact]
    public void Player_that_left_mid_round_can_rejoin_their_seat()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var id = f.Id(1);
        f.Ok(new Disconnect(id));
        f.Clock.AdvanceSeconds(61);
        f.Tick();
        Assert.True(f.Get(id).HasLeft);
        f.Ok(new JoinRoom(GameFixture.Device(1), "whatever"));
        Assert.False(f.Get(id).HasLeft);
        Assert.True(f.Get(id).IsConnected);
    }

    [Fact]
    public void Submitter_who_disconnects_still_gets_auto_assigned_name()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Ok(new Disconnect(f.Id(3)));
        f.Clock.AdvanceSeconds(90);
        f.Tick();
        Assert.Contains(f.Id(3), f.Round.AutoAssigned);
    }
}
