using System.Text.Json;
using Empire.Core;
using Empire.Core.Contracts;

namespace Empire.Tests.Core;

/// <summary>Asserts on the serialized projection, so a leak in any field (present or future) is caught.</summary>
public class ProjectionSecrecyTests
{
    private static string Json(PlayerView v) => JsonSerializer.Serialize(v);

    private static void AssertNoSecretsFor(GameFixture f, Guid viewer, IEnumerable<string> forbidden)
    {
        var json = Json(f.ViewFor(viewer));
        foreach (var name in forbidden) Assert.DoesNotContain(name, json);
        Assert.DoesNotContain("device-", json); // rejoin credentials never leave the server
    }

    [Fact]
    public void During_submission_a_player_only_sees_their_own_name()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        for (var i = 0; i < 3; i++) f.Ok(new SubmitName(f.Id(i), GameFixture.NameFor(i)));

        for (var i = 0; i < 4; i++)
        {
            var v = f.ViewFor(f.Id(i));
            Assert.Equal(3, v.SubmittedCount);
            Assert.Null(v.NameList);
            AssertNoSecretsFor(f, f.Id(i), Enumerable.Range(0, 3).Where(j => j != i).Select(GameFixture.NameFor));
        }
        Assert.Equal(GameFixture.NameFor(1), f.ViewFor(f.Id(1)).YourName);
    }

    [Fact]
    public void Reveal_shows_list_without_marking_decoys_or_owners()
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { DecoyCount = 2 }).StartAndSubmitAll();
        var v = f.ViewFor(f.Id(0));
        Assert.Equal(6, v.NameList!.Count);
        Assert.All(v.Players, p => Assert.Null(p.RevealedName));
        Assert.Null(v.Result);
        var json = Json(v);
        Assert.DoesNotContain("IsDecoy", json);
        Assert.DoesNotContain("SubmitterId", json);
        Assert.Equal(f.Round.NameList, v.NameList); // same shuffled order, nothing annotated
    }

    [Fact]
    public void List_is_withheld_once_reveal_ends()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var decoy = f.Round.Decoys[0];
        for (var i = 0; i < 4; i++)
        {
            var v = f.ViewFor(f.Id(i));
            Assert.Null(v.NameList);
            AssertNoSecretsFor(f, f.Id(i), Enumerable.Range(0, 4).Where(j => j != i).Select(GameFixture.NameFor).Append(decoy));
        }
    }

    [Fact]
    public void Always_visible_mode_keeps_list_during_guessing_but_still_hides_owners()
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { RevealMode = RevealMode.AlwaysVisible }).ToGuessing();
        var v = f.ViewFor(f.Id(0));
        Assert.Equal(5, v.NameList!.Count);
        Assert.All(v.Players, p => Assert.Null(p.RevealedName));
    }

    [Fact]
    public void Only_absorbed_players_names_become_public()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var (a, b) = (f.Id(0), f.Id(1));
        f.Correct(a, b);
        var json = Json(f.ViewFor(f.Id(3)));
        Assert.Contains(GameFixture.NameFor(1), json);
        Assert.DoesNotContain(GameFixture.NameFor(0), json);
        Assert.DoesNotContain(GameFixture.NameFor(2), json);
        Assert.DoesNotContain(f.Round.Decoys[0], json);
    }

    [Fact]
    public void Wrong_guesses_are_public_but_do_not_reveal_anything_else()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        f.ForceTurn(f.Id(0));
        f.Ok(new MakeGuess(f.Id(0), f.Id(1), "Some Guess"));
        var v = f.ViewFor(f.Id(2));
        Assert.Equal("Some Guess", v.Log.Single().Guess);
        Assert.False(v.Log.Single().Correct);
        AssertNoSecretsFor(f, f.Id(2), [GameFixture.NameFor(0), GameFixture.NameFor(1), GameFixture.NameFor(3)]);
    }

    [Fact]
    public void Guess_log_hidden_in_memory_mode_until_round_over()
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { GuessLogVisible = false }).ToGuessing();
        f.ForceTurn(f.Id(0));
        f.Ok(new MakeGuess(f.Id(0), f.Id(1), "Some Guess"));
        Assert.Empty(f.ViewFor(f.Id(2)).Log);
        Assert.DoesNotContain("Some Guess", Json(f.ViewFor(f.Id(2))));
    }

    [Fact]
    public void Round_over_reveals_everything_including_decoys()
    {
        var f = new GameFixture().WithPlayers(4).ToGuessing();
        var a = f.Id(0);
        f.Correct(a, f.Id(1));
        f.Correct(a, f.Id(2));
        f.Correct(a, f.Id(3));
        var v = f.ViewFor(f.Id(2));
        Assert.Equal(Phase.RoundOver, v.Phase);
        Assert.Equal(5, v.Result!.Entries.Count);
        Assert.Single(v.Result.Entries, e => e.IsDecoy);
        Assert.Equal(GameFixture.NameFor(0), v.Result.Entries.Single(e => e.SubmitterId == a).Name);
        Assert.Equal(a, Assert.Single(v.Result.WinnerIds));
        Assert.All(v.Players, p => Assert.NotNull(p.RevealedName));
    }

    [Fact]
    public void Lobby_view_has_no_round_data()
    {
        var f = new GameFixture().WithPlayers(4);
        var v = f.ViewFor(f.Id(0));
        Assert.Null(v.YourName);
        Assert.Null(v.NameList);
        Assert.Empty(v.Log);
        Assert.DoesNotContain("device-", Json(v));
    }
}
