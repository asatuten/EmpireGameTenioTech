using Empire.Core;

namespace Empire.Tests.Core;

public class SubmissionAndRevealTests
{
    [Theory]
    [InlineData("Beyoncé", "beyonce")]
    [InlineData("  Mr. T  ", "mrt")]
    [InlineData("Jean-Luc Picard", "jeanlucpicard")]
    [InlineData("R2-D2", "r2d2")]
    public void Normalization_strips_case_whitespace_punctuation_and_accents(string input, string expected) =>
        Assert.Equal(expected, NameNormalizer.Normalize(input));

    [Fact]
    public void Start_opens_submissions_with_default_90s_timer()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        Assert.Equal(Phase.Submitting, f.State.Phase);
        Assert.Equal(f.Clock.UtcNow.AddSeconds(90), f.State.PhaseDeadline);
    }

    [Theory]
    [InlineData("A")]
    [InlineData(" A ")]
    [InlineData("--")]
    [InlineData("This name is far too long for the game")]
    public void Names_must_be_2_to_30_characters(string name)
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Fail(new SubmitName(f.Id(1), name), ErrorCode.InvalidName);
    }

    [Fact]
    public void Duplicate_submission_is_rejected_with_only_a_generic_message()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Ok(new SubmitName(f.Id(0), "Darth Vader"));
        var err = f.Fail(new SubmitName(f.Id(1), "  darth-VADER! "), ErrorCode.NameTaken);
        Assert.Equal("That name is taken, pick another.", err.Message);
        Assert.DoesNotContain("Player0", err.Message);
        f.Ok(new SubmitName(f.Id(1), "Luke Skywalker"));
    }

    [Fact]
    public void A_player_submits_only_once()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Ok(new SubmitName(f.Id(0), "Darth Vader"));
        f.Fail(new SubmitName(f.Id(0), "Yoda"), ErrorCode.AlreadySubmitted);
    }

    [Fact]
    public void Submitting_outside_the_phase_fails()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Fail(new SubmitName(f.Id(0), "Yoda"), ErrorCode.WrongPhase);
    }

    [Fact]
    public void When_everyone_submits_the_reveal_starts_with_names_plus_decoys()
    {
        var f = new GameFixture().WithPlayers(4).StartAndSubmitAll();
        Assert.Equal(Phase.Revealing, f.State.Phase);
        Assert.Single(f.Round.Decoys);
        Assert.Equal(5, f.Round.NameList.Count);
        Assert.Equal(f.Round.Submissions.Values.Concat(f.Round.Decoys).Order(), f.Round.NameList.Order());
        // normal: 20s + 3s per name
        Assert.Equal(f.Clock.UtcNow.AddSeconds(20 + 3 * 5), f.State.PhaseDeadline);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Decoy_count_is_honoured_and_decoys_never_duplicate_real_names(int decoys)
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { DecoyCount = decoys });
        f.Ok(new StartRound(f.Id(0)));
        // Players deliberately submit names that are in the decoy pool.
        f.Ok(new SubmitName(f.Id(0), "decoy alpha"));
        f.Ok(new SubmitName(f.Id(1), "DECOY BRAVO"));
        f.Ok(new SubmitName(f.Id(2), "Decoy-Charlie"));
        f.Ok(new SubmitName(f.Id(3), "Real Name"));

        Assert.Equal(decoys, f.Round.Decoys.Count);
        var all = f.Round.NameList.Select(NameNormalizer.Normalize).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Missing_submissions_get_random_pool_names_when_timer_expires()
    {
        var f = new GameFixture().WithPlayers(4);
        f.Ok(new StartRound(f.Id(0)));
        f.Ok(new SubmitName(f.Id(0), "Decoy Alpha"));
        f.Clock.AdvanceSeconds(89);
        f.Tick();
        Assert.Equal(Phase.Submitting, f.State.Phase);

        f.Clock.AdvanceSeconds(1);
        f.Tick();
        Assert.Equal(Phase.Revealing, f.State.Phase);
        Assert.Equal(4, f.Round.Submissions.Count);
        Assert.Equal(3, f.Round.AutoAssigned.Count);
        Assert.DoesNotContain(f.Id(0), f.Round.AutoAssigned);
        foreach (var id in f.Round.AutoAssigned) Assert.Contains(f.Round.Submissions[id], GameFixture.Pool);

        var all = f.Round.NameList.Select(NameNormalizer.Normalize).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Exhausted_pool_falls_back_to_generated_unique_names()
    {
        var f = new GameFixture(pool: ["Only One"]).WithPlayers(4, new GameSettings { DecoyCount = 3 });
        f.Ok(new StartRound(f.Id(0)));
        f.Ok(new CloseSubmissions(f.Id(0)));
        var all = f.Round.NameList.Select(NameNormalizer.Normalize).ToList();
        Assert.Equal(7, all.Count);
        Assert.Equal(7, all.Distinct().Count());
    }

    [Fact]
    public void With_timer_off_there_is_no_deadline_and_host_can_close_submissions()
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { SubmissionTimerSeconds = null });
        f.Ok(new StartRound(f.Id(0)));
        Assert.Null(f.State.PhaseDeadline);
        f.Clock.AdvanceSeconds(10_000);
        f.Tick();
        Assert.Equal(Phase.Submitting, f.State.Phase);

        f.Fail(new CloseSubmissions(f.Id(1)), ErrorCode.NotHost);
        f.Ok(new CloseSubmissions(f.Id(0)));
        Assert.Equal(Phase.Revealing, f.State.Phase);
        Assert.Equal(4, f.Round.AutoAssigned.Count);
    }

    [Theory]
    [InlineData(RevealMode.Short, 10 + 2 * 5)]
    [InlineData(RevealMode.Normal, 20 + 3 * 5)]
    [InlineData(RevealMode.Long, 30 + 5 * 5)]
    public void Reveal_duration_depends_on_mode_and_name_count(RevealMode mode, int seconds)
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { RevealMode = mode });
        f.StartAndSubmitAll();
        Assert.Equal(f.Clock.UtcNow.AddSeconds(seconds), f.State.PhaseDeadline);

        f.Clock.AdvanceSeconds(seconds - 1);
        f.Tick();
        Assert.Equal(Phase.Revealing, f.State.Phase);
        f.Clock.AdvanceSeconds(1);
        f.Tick();
        Assert.Equal(Phase.Guessing, f.State.Phase);
    }

    [Fact]
    public void Always_visible_mode_goes_straight_to_guessing()
    {
        var f = new GameFixture().WithPlayers(4, new GameSettings { RevealMode = RevealMode.AlwaysVisible });
        f.StartAndSubmitAll();
        Assert.Equal(Phase.Guessing, f.State.Phase);
    }
}
