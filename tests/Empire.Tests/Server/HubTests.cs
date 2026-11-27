using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.Tests.Server;

public class HubTests
{
    internal static string NameFor(int i) => $"Secret Celebrity {(char)('K' + i)}";

    /// <summary>Drives a room through submission and reveal into guessing.</summary>
    internal static async Task ToGuessingAsync(ServerHarness h, List<TestClient> players)
    {
        Assert.True((await players[0].InvokeAsync(HubMethods.StartRound)).Ok);
        for (var i = 0; i < players.Count; i++)
        {
            var r = await players[i].InvokeAsync(HubMethods.SubmitName, NameFor(i));
            Assert.True(r.Ok, r.Message);
        }
        var revealing = await players[0].WaitForAsync(v => v.Phase == Phase.Revealing);
        await h.AdvanceAsync(revealing.PhaseDeadline!.Value - h.Clock.UtcNow);
        foreach (var p in players) await p.WaitForAsync(v => v.Phase == Phase.Guessing);
    }

    internal static TestClient Client(List<TestClient> players, Guid id) => players.Single(p => p.View.YouId == id);

    [Fact]
    public async Task Create_and_join_room()
    {
        await using var h = await ServerHarness.StartAsync();
        var (code, players) = await h.CreateRoomWithAsync(4);

        Assert.Matches("^[A-HJ-NP-Z]{5}$", code);
        var view = players[3].View;
        Assert.Equal(Phase.Lobby, view.Phase);
        Assert.Equal(4, view.Players.Count);
        Assert.Equal(players[0].View.YouId, view.HostId);
    }

    [Fact]
    public async Task Join_is_case_insensitive_and_unknown_room_fails()
    {
        await using var h = await ServerHarness.StartAsync();
        var (code, _) = await h.CreateRoomWithAsync(1);
        var c = await h.ConnectAsync("lower");
        Assert.True((await c.InvokeAsync(HubMethods.JoinRoom, code.ToLowerInvariant(), "lower", "Lowly")).Ok);

        var d = await h.ConnectAsync("nobody");
        var r = await d.InvokeAsync(HubMethods.JoinRoom, "ZZZZZ", "nobody", "Nobody");
        Assert.False(r.Ok);
        Assert.Equal(ErrorCode.RoomNotFound, r.Error);
    }

    [Fact]
    public async Task Commands_without_a_room_fail()
    {
        await using var h = await ServerHarness.StartAsync();
        var c = await h.ConnectAsync("lonely");
        var r = await c.InvokeAsync(HubMethods.StartRound);
        Assert.Equal(ErrorCode.UnknownPlayer, r.Error);
    }

    [Fact]
    public async Task Non_host_cannot_start()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        Assert.Equal(ErrorCode.NotHost, (await players[1].InvokeAsync(HubMethods.StartRound)).Error);
    }

    [Fact]
    public async Task Host_can_update_settings_and_everyone_sees_them()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        var settings = new GameSettings { DecoyCount = 3, RevealMode = RevealMode.Long, TurnTimerSeconds = null, CategoryPrompt = "Cartoons" };
        Assert.True((await players[0].InvokeAsync(HubMethods.UpdateSettings, settings)).Ok);
        var v = await players[2].WaitForAsync(v => v.Settings.CategoryPrompt == "Cartoons");
        Assert.Equal(settings, v.Settings);
    }

    [Fact]
    public async Task Full_round_plays_to_completion_over_the_wire()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        await ToGuessingAsync(h, players);

        // The current emperor correctly guesses every other emperor in turn.
        var emperor = Client(players, players[0].View.CurrentTurnId!.Value);
        var others = players.Where(p => p != emperor).ToList();
        foreach (var target in others)
        {
            var name = NameFor(players.IndexOf(target));
            var r = await emperor.InvokeAsync(HubMethods.MakeGuess, target.View.YouId, name.ToUpperInvariant());
            Assert.True(r.Ok, r.Message);
        }

        foreach (var p in players)
        {
            var v = await p.WaitForAsync(v => v.Phase == Phase.RoundOver);
            Assert.Equal(emperor.View.YouId, Assert.Single(v.Result!.WinnerIds));
            Assert.Equal(1, v.Players.Single(x => x.Id == emperor.View.YouId).Score);
        }

        // The host can start another round with the same players.
        Assert.True((await players[0].InvokeAsync(HubMethods.StartRound)).Ok);
        var next = await players[1].WaitForAsync(v => v.Phase == Phase.Submitting);
        Assert.Equal(2, next.RoundNumber);
    }

    [Fact]
    public async Task Wrong_guess_passes_turn_to_target_and_is_broadcast()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        await ToGuessingAsync(h, players);

        var guesser = Client(players, players[0].View.CurrentTurnId!.Value);
        var target = players.First(p => p != guesser);
        Assert.True((await guesser.InvokeAsync(HubMethods.MakeGuess, target.View.YouId, "Nobody At All")).Ok);

        foreach (var p in players)
        {
            var v = await p.WaitForAsync(v => v.CurrentTurnId == target.View.YouId && v.Log.Count == 1);
            Assert.False(v.Log[0].Correct);
            Assert.Equal("Nobody At All", v.Log[0].Guess);
        }
        Assert.Equal(ErrorCode.NotYourTurn, (await guesser.InvokeAsync(HubMethods.MakeGuess, target.View.YouId, "x x")).Error);
    }

    [Fact]
    public async Task Turn_times_out_on_the_server()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        await ToGuessingAsync(h, players);
        var first = players[0].View.CurrentTurnId!.Value;
        await h.AdvanceAsync(TimeSpan.FromSeconds(60));
        var v = await players[0].WaitForAsync(v => v.CurrentTurnId != first);
        Assert.NotNull(v.CurrentTurnId);
    }

    [Fact]
    public async Task Dropped_connection_can_rejoin_the_same_seat()
    {
        await using var h = await ServerHarness.StartAsync();
        var (code, players) = await h.CreateRoomWithAsync(4);
        await ToGuessingAsync(h, players);
        var victim = players[2];
        var id = victim.View.YouId;

        await victim.ReconnectAsNewConnectionAsync();
        await players[0].WaitForAsync(v => v.Players.Single(p => p.Id == id).IsConnected == false);

        var r = await victim.InvokeAsync(HubMethods.Rejoin, code, victim.DeviceId);
        Assert.True(r.Ok, r.Message);
        var view = await victim.WaitForAsync(v => v.Players.Single(p => p.Id == id).IsConnected);
        Assert.Equal(id, view.YouId);
        Assert.Equal(Phase.Guessing, view.Phase);
        Assert.Equal(NameFor(2), view.YourName);
        await players[0].WaitForAsync(v => v.Players.Single(p => p.Id == id).IsConnected);
    }

    [Fact]
    public async Task Rejoin_to_an_unknown_room_or_seat_fails()
    {
        await using var h = await ServerHarness.StartAsync();
        var (code, _) = await h.CreateRoomWithAsync(2);
        var stranger = await h.ConnectAsync("stranger");
        Assert.Equal(ErrorCode.UnknownPlayer, (await stranger.InvokeAsync(HubMethods.Rejoin, code, "stranger")).Error);
        Assert.Equal(ErrorCode.RoomNotFound, (await stranger.InvokeAsync(HubMethods.Rejoin, "QQQQQ", "stranger")).Error);
    }

    [Fact]
    public async Task Idle_room_expires_after_30_minutes_and_clients_are_told()
    {
        await using var h = await ServerHarness.StartAsync();
        var (code, players) = await h.CreateRoomWithAsync(4);
        await h.AdvanceAsync(TimeSpan.FromMinutes(29));
        Assert.True(h.Rooms.TryGetRoom(code, out _));

        await h.AdvanceAsync(TimeSpan.FromMinutes(1));
        Assert.False(h.Rooms.TryGetRoom(code, out _));
        foreach (var p in players) await p.WaitForClosedAsync();
        Assert.Equal(ErrorCode.RoomNotFound, (await players[0].InvokeAsync(HubMethods.Rejoin, code, players[0].DeviceId)).Error);
    }

    [Fact]
    public async Task Last_player_leaving_closes_the_room()
    {
        await using var h = await ServerHarness.StartAsync();
        var (code, players) = await h.CreateRoomWithAsync(2);
        await players[0].InvokeAsync(HubMethods.LeaveRoom);
        await players[1].WaitForAsync(v => v.Players.Count == 1 && v.HostId == v.YouId);
        await players[1].InvokeAsync(HubMethods.LeaveRoom);
        Assert.False(h.Rooms.TryGetRoom(code, out _));
    }
}
