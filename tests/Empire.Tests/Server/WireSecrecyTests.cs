using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.Tests.Server;

/// <summary>
/// Inspects the raw JSON every client actually receives. These are the hard secrecy guarantees:
/// no unrevealed names, no decoy identities, no name list outside the reveal window, no device ids.
/// </summary>
public class WireSecrecyTests
{
    private static string NameFor(int i) => HubTests.NameFor(i);

    private static void AssertAbsent(TestClient client, IEnumerable<string> secrets, string when)
    {
        foreach (var raw in client.RawUpdates)
        {
            foreach (var s in secrets) Assert.False(raw.Contains(s, StringComparison.OrdinalIgnoreCase), $"{client.DeviceId} received '{s}' {when}: {raw}");
            Assert.DoesNotContain("device-", raw);
        }
    }

    [Fact]
    public async Task Submission_phase_leaks_nothing_and_duplicate_is_only_told_to_the_submitter()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        Assert.True((await players[0].InvokeAsync(HubMethods.StartRound)).Ok);
        foreach (var p in players) await p.WaitForAsync(v => v.Phase == Phase.Submitting);
        foreach (var p in players) p.ClearRaw();

        Assert.True((await players[0].InvokeAsync(HubMethods.SubmitName, NameFor(0))).Ok);
        var dup = await players[1].InvokeAsync(HubMethods.SubmitName, NameFor(0).ToLowerInvariant());
        Assert.False(dup.Ok);
        Assert.Equal(ErrorCode.NameTaken, dup.Error);
        Assert.Equal("That name is taken, pick another.", dup.Message);
        Assert.True((await players[1].InvokeAsync(HubMethods.SubmitName, NameFor(1))).Ok);

        foreach (var p in players) await p.WaitForAsync(v => v.SubmittedCount == 2);
        for (var i = 0; i < 4; i++)
        {
            var others = Enumerable.Range(0, 2).Where(j => j != i).Select(NameFor);
            AssertAbsent(players[i], others, "during submission");
            Assert.All(players[i].RawUpdates, raw => Assert.DoesNotContain("taken", raw));
        }
    }

    [Fact]
    public async Task Name_list_is_only_sent_during_reveal_and_names_stay_secret_until_absorbed()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(5);
        Assert.True((await players[0].InvokeAsync(HubMethods.UpdateSettings, new GameSettings { DecoyCount = 2 })).Ok);
        Assert.True((await players[0].InvokeAsync(HubMethods.StartRound)).Ok);
        for (var i = 0; i < players.Count; i++) Assert.True((await players[i].InvokeAsync(HubMethods.SubmitName, NameFor(i))).Ok);

        // Reveal: everyone gets the list, but nothing tying names to players or marking decoys.
        foreach (var p in players)
        {
            var v = await p.WaitForAsync(v => v.Phase == Phase.Revealing);
            Assert.Equal(7, v.NameList!.Count);
            Assert.All(v.Players, x => Assert.Null(x.RevealedName));
            Assert.Null(v.Result);
        }
        var decoys = players[0].View.NameList!.Except(Enumerable.Range(0, 5).Select(NameFor)).ToList();
        Assert.Equal(2, decoys.Count);
        foreach (var raw in players[0].RawUpdates) Assert.DoesNotContain("\"isDecoy\":true", raw);

        foreach (var p in players) p.ClearRaw();
        var revealing = players[0].View;
        await h.AdvanceAsync(revealing.PhaseDeadline!.Value - h.Clock.UtcNow);
        foreach (var p in players) await p.WaitForAsync(v => v.Phase == Phase.Guessing);

        // Guessing: a wrong guess, then a turn timeout. Still nothing leaks.
        var guesser = HubTests.Client(players, players[0].View.CurrentTurnId!.Value);
        var wrongTarget = players.First(p => p != guesser);
        Assert.True((await guesser.InvokeAsync(HubMethods.MakeGuess, wrongTarget.View.YouId, "Just A Bluff")).Ok);
        await h.AdvanceAsync(TimeSpan.FromSeconds(60));
        foreach (var p in players) await p.WaitForAsync(v => v.Log.Count == 1);

        for (var i = 0; i < players.Count; i++)
        {
            var secrets = Enumerable.Range(0, 5).Where(j => j != i).Select(NameFor).Concat(decoys);
            AssertAbsent(players[i], secrets, "during guessing");
            Assert.Null(players[i].View.NameList);
            Assert.Equal(NameFor(i), players[i].View.YourName);
        }

        // A correct guess makes exactly that one name public.
        foreach (var p in players) p.ClearRaw();
        var emperor = HubTests.Client(players, players[0].View.CurrentTurnId!.Value);
        var victim = players.First(p => p != emperor);
        var victimIndex = players.IndexOf(victim);
        Assert.True((await emperor.InvokeAsync(HubMethods.MakeGuess, victim.View.YouId, NameFor(victimIndex))).Ok);
        foreach (var p in players) await p.WaitForAsync(v => v.Log.Count == 2);

        for (var i = 0; i < players.Count; i++)
        {
            Assert.Contains(players[i].RawUpdates, raw => raw.Contains(NameFor(victimIndex)));
            var secrets = Enumerable.Range(0, 5).Where(j => j != i && j != victimIndex).Select(NameFor).Concat(decoys);
            AssertAbsent(players[i], secrets, "after one absorption");
        }
    }

    [Fact]
    public async Task Round_over_reveals_everything_including_decoys()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        await HubTests.ToGuessingAsync(h, players);
        var emperor = HubTests.Client(players, players[0].View.CurrentTurnId!.Value);
        foreach (var t in players.Where(p => p != emperor))
            Assert.True((await emperor.InvokeAsync(HubMethods.MakeGuess, t.View.YouId, NameFor(players.IndexOf(t)))).Ok);

        var v = await players[1].WaitForAsync(v => v.Phase == Phase.RoundOver);
        Assert.Equal(5, v.Result!.Entries.Count);
        Assert.Single(v.Result.Entries, e => e.IsDecoy);
        for (var i = 0; i < 4; i++)
            Assert.Equal(NameFor(i), v.Result.Entries.Single(e => e.SubmitterId == players[i].View.YouId).Name);
    }

    [Fact]
    public async Task Empire_chat_is_only_delivered_to_that_empire()
    {
        await using var h = await ServerHarness.StartAsync();
        var (_, players) = await h.CreateRoomWithAsync(4);
        await HubTests.ToGuessingAsync(h, players);
        var emperor = HubTests.Client(players, players[0].View.CurrentTurnId!.Value);
        var subject = players.First(p => p != emperor);
        Assert.True((await emperor.InvokeAsync(HubMethods.MakeGuess, subject.View.YouId, NameFor(players.IndexOf(subject)))).Ok);
        foreach (var p in players) p.ClearRaw();

        Assert.True((await subject.InvokeAsync(HubMethods.SendChat, "zebra-plan-alpha")).Ok);
        await emperor.WaitForAsync(v => v.Chat.Count == 1);
        await subject.WaitForAsync(v => v.Chat.Count == 1);

        foreach (var outsider in players.Where(p => p != emperor && p != subject))
        {
            await outsider.WaitForAsync(_ => outsider.RawUpdates.Count > 0);
            AssertAbsent(outsider, ["zebra-plan-alpha"], "from another empire's chat");
        }
    }
}
