using Empire.Core;

namespace Empire.Tests.Core;

public class LobbyTests
{
    [Fact]
    public void Creator_is_host_and_only_player()
    {
        var f = new GameFixture().WithPlayers(1);
        Assert.Single(f.State.Players);
        Assert.Equal(f.Id(0), f.State.HostId);
        Assert.Equal(Phase.Lobby, f.State.Phase);
    }

    [Fact]
    public void Room_holds_at_most_twelve_players()
    {
        var f = new GameFixture().WithPlayers(12);
        f.Fail(new JoinRoom("device-13", "Late"), ErrorCode.RoomFull);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData("ThisDisplayNameIsWayTooLong")]
    public void Invalid_display_names_are_rejected(string name)
    {
        var f = new GameFixture().WithPlayers(1);
        f.Fail(new JoinRoom("x", name), ErrorCode.InvalidDisplayName);
    }

    [Fact]
    public void Display_names_must_be_unique_after_normalization()
    {
        var f = new GameFixture().WithPlayers(2);
        f.Fail(new JoinRoom("x", " player 1 "), ErrorCode.DisplayNameTaken);
    }

    [Fact]
    public void Same_device_reclaims_its_seat_instead_of_taking_a_new_one()
    {
        var f = new GameFixture().WithPlayers(3);
        var id = f.Id(1);
        f.Ok(new Disconnect(id));
        f.Ok(new JoinRoom(GameFixture.Device(1), "Different Name"));
        Assert.Equal(3, f.State.Players.Count);
        Assert.True(f.Get(id).IsConnected);
        Assert.Equal("Player1", f.Get(id).DisplayName);
    }

    [Fact]
    public void Reconnect_with_unknown_device_fails()
    {
        var f = new GameFixture().WithPlayers(1);
        f.Fail(new Reconnect("nope"), ErrorCode.UnknownPlayer);
    }

    [Fact]
    public void Cannot_join_mid_round_but_can_join_at_round_over()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Fail(new JoinRoom("new", "Newbie"), ErrorCode.RoundInProgress);

        f.State = f.State with { Phase = Phase.RoundOver };
        f.Ok(new JoinRoom("new", "Newbie"));
        Assert.Equal(5, f.State.Players.Count);
    }

    [Fact]
    public void Start_requires_four_players()
    {
        var f = new GameFixture().WithPlayers(3);
        f.Fail(new StartRound(f.Id(0)), ErrorCode.NotEnoughPlayers);
        f.Ok(new JoinRoom("d4", "Fourth"));
        f.Ok(new StartRound(f.Id(0)));
        Assert.Equal(Phase.Submitting, f.State.Phase);
    }

    [Fact]
    public void Only_host_can_start_or_change_settings()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Fail(new StartRound(f.Id(1)), ErrorCode.NotHost);
        f.Fail(new UpdateSettings(f.Id(1), new GameSettings { DecoyCount = 2 }), ErrorCode.NotHost);
    }

    [Theory]
    [InlineData(-1, 60, 60)]
    [InlineData(4, 60, 60)]
    [InlineData(1, 45, 60)]
    [InlineData(1, 60, 10)]
    public void Invalid_settings_are_rejected(int decoys, int submit, int turn)
    {
        var f = new GameFixture().WithPlayers(4);
        f.Fail(new UpdateSettings(f.Id(0), new GameSettings { DecoyCount = decoys, SubmissionTimerSeconds = submit, TurnTimerSeconds = turn }), ErrorCode.InvalidSettings);
    }

    [Fact]
    public void Settings_cannot_change_mid_round()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Fail(new UpdateSettings(f.Id(0), GameSettings.Default), ErrorCode.WrongPhase);
    }

    [Fact]
    public void Blank_category_prompt_is_stored_as_null_and_text_is_trimmed()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new UpdateSettings(f.Id(0), new GameSettings { CategoryPrompt = "   " }));
        Assert.Null(f.State.Settings.CategoryPrompt);
        f.Ok(new UpdateSettings(f.Id(0), new GameSettings { CategoryPrompt = "  fictional characters " }));
        Assert.Equal("fictional characters", f.State.Settings.CategoryPrompt);
    }

    [Fact]
    public void Host_leaving_passes_host_to_longest_connected_player()
    {
        var f = new GameFixture().WithPlayers(4);
        var (p1, p2) = (f.Id(1), f.Id(2));
        f.Ok(new Disconnect(p1)); // earliest remaining seat but not connected
        f.Ok(new LeaveRoom(f.Id(0)));
        Assert.Equal(p2, f.State.HostId);
        Assert.Equal(3, f.State.Players.Count); // removed in lobby
    }

    [Fact]
    public void Host_disconnect_keeps_host_until_grace_expires()
    {
        var f = new GameFixture().WithPlayers(4);
        var host = f.Id(0);
        f.Ok(new Disconnect(host));
        f.Clock.AdvanceSeconds(59);
        f.Tick();
        Assert.Equal(host, f.State.HostId);

        f.Clock.AdvanceSeconds(1);
        f.Tick();
        Assert.Equal(f.Id(0), f.State.Players.OrderBy(p => p.Seat).First().Id); // host removed, next is now first
        Assert.NotEqual(host, f.State.HostId);
        Assert.Null(f.State.FindPlayer(host));
    }

    [Fact]
    public void Reconnecting_within_grace_keeps_the_seat()
    {
        var f = new GameFixture().WithPlayers(4);
        var id = f.Id(2);
        f.Ok(new Disconnect(id));
        f.Clock.AdvanceSeconds(30);
        f.Ok(new Reconnect(GameFixture.Device(2)));
        f.Clock.AdvanceSeconds(60);
        f.Tick();
        Assert.True(f.Get(id).IsConnected);
    }

    [Fact]
    public void Tick_without_changes_returns_same_state_instance()
    {
        var f = new GameFixture().WithPlayers(4);
        var before = f.State;
        var result = f.Engine.Execute(before, Tick.Instance);
        Assert.Same(before, result.State);
        Assert.Empty(result.Events);
    }
}
