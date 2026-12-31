namespace PickAFight.Tests;

/// <summary>The sums in Rules.cs and Speed.cs: who comes next, who won, how hard an army is, the Gauntlet and the frame rate line.</summary>
public sealed class RulesTests
{
    static void Check(string what, bool good) => Assert.True(good, what);

    [Fact]
    public void Squads_come_in_their_shares()
    {
        int[] sent = new int[3];
        for (int i = 0; i < 100; i++) sent[Rules.NextSquad([70, 20, 10], sent)]++;
        Check("squads come in their shares", sent is [70, 20, 10]);
        Check("one squad only", Rules.NextSquad([5], [3]) == 0);
    }

    [Fact]
    public void Near_and_free_targets_come_first()
    {
        Check("a nearer target is better", Rules.TargetScore(100, 0) < Rules.TargetScore(400, 0));
        Check("a mobbed target is worse", Rules.TargetScore(100, 10) > Rules.TargetScore(400, 0));
    }

    [Fact]
    public void A_side_wins_when_the_other_is_quiet()
    {
        Check("nobody has won yet", Rules.Judge(0, Rules.QuietTicks - 1) == Rules.Verdict.None);
        Check("the army wins", Rules.Judge(0, Rules.QuietTicks) == Rules.Verdict.A);
        Check("you win", Rules.Judge(Rules.QuietTicks, 0) == Rules.Verdict.B);
        Check("called off, one crab left", Rules.Ahead(1, 8, 9, 10) == Rules.Verdict.B);
        Check("called off before a blow", Rules.Ahead(20, 20, 10, 10) == Rules.Verdict.Draw);
        Check("a draw", Rules.Judge(Rules.QuietTicks, Rules.QuietTicks) == Rules.Verdict.Draw);
    }

    [Fact]
    public void Someone_who_just_woke_up_does_not_keep_the_fight_going()
    {
        Check("everybody down counts", Rules.Quiet(30, 15, anybody: false, steady: false) == 45);
        Check("a wake-up only holds the count", Rules.Quiet(30, 15, anybody: true, steady: false) == 30);
        Check("back on their feet, it starts over", Rules.Quiet(30, 15, anybody: true, steady: true) == 0);
        // The bench: up for half a second, down for one, over and over.
        int quiet = 0, t = 0;
        while (Rules.Judge(0, quiet) == Rules.Verdict.None && t < 9000) { quiet = Rules.Quiet(quiet, 15, anybody: t % 45 == 0, steady: false); t += 15; }
        Check("over within ten seconds", t <= 300);
    }

    [Fact]
    public void Raids_come_from_four_sides()
    {
        Check("four sides", Enumerable.Range(0, 4).Select(Rules.Side).Distinct().Count() == 4 && Rules.Sides.Length == 4);
    }

    [Fact]
    public void Harder_armies_rate_higher()
    {
        Check("more people are harder", Rules.Hardness(20, 5) > Rules.Hardness(10, 5));
        Check("three masters beat ten starvelings", Rules.Hardness(3, Rules.Weight(43, 2187)) > Rules.Hardness(10, Rules.Weight(.92, 166)));
        Check("fists count for what they do", Rules.Weight(90, 2857) > Rules.Weight(43, 2187));
    }

    [Fact]
    public void The_Gauntlet_goes_on_after_a_win_only()
    {
        var g = new Gauntlet { Queue = ["a", "b", "c"] };
        g.Over(true, 10); Check("a win goes on", g is { Round: 1, Won: 1, Next: "b" });
        g.Over(false, 10); Check("a loss stays", g is { Round: 1, Lost: 1, Next: "b" });
        g.Skip(); g.Over(true, 10); Check("it ends", g is { Done: true, Next: null, Won: 2, Skipped: 1, Seconds: 30 });
        g.Over(true, 10); g.Skip(); Check("nothing counts after the end", g is { Won: 2, Skipped: 1, Round: 3 });
    }

    [Fact]
    public void The_frame_rate_leaves_out_the_pauses()
    {
        var fps = new Speed();
        void Run(bool on, double seconds, int rate, bool paused = false) { for (int i = 0; i < seconds * rate; i++) fps.Frame(on, "A", 60, paused, 2, 1.0 / rate); }
        Run(false, 3.1, 100); Run(true, 4, 50); Run(true, 2, 25); Run(true, 5, 4, true);
        string? said = fps.Frame(false, "", 0, false, 1, .01);
        Check("the frame rate of a fight, less the pauses", said is not null && said.Contains("A, 60 people, 6 s: 42 on average, 25 in the slowest second, longest frame 40 ms, 100 before the fight, speed up to 2x"));
        Check("it is said once", fps.Frame(false, "", 0, false, 1, .01) is null);
    }

    [Fact]
    public void The_owner_of_a_clans_server_decides()
    {
        Check("off is off", Rules.Refusal(Rules.Clans.Off, true, false) is not null);
        Check("a raid on your own base", Rules.Refusal(Rules.Clans.OwnBase, true, false) is null);
        Check("no raid on your squad", Rules.Refusal(Rules.Clans.OwnBase, false, false) is not null);
        Check("no two armies", Rules.Refusal(Rules.Clans.OwnBase, true, true) is not null);
        Check("everything", Rules.Refusal(Rules.Clans.Everything, false, true) is null);
        Check("own base until the owner says otherwise", new Settings().Where == Rules.Clans.OwnBase && new Settings().ClansMost == 200);
    }

    [Fact]
    public void Each_clan_sees_its_own()
    {
        var run = new GauntletView([], 0, 0, 0, 0, true, 0, 0);
        var all = FightView.None with { Clans = true, Phase = "Over", Clan = 7, Note = "for seven", IsRound = true, Sides = [new(7, "Seven's Home", run), new(8, null, null)] };
        Check("the one who fights", all.As(7) is { Taken: false, Base: "Seven's Home", Gauntlet: not null, Note: "for seven", IsRound: true });
        Check("another one", all.As(8) is { Taken: true, Base: null, Gauntlet: null, Note: "", IsRound: false });
        Check("no fight, nothing taken", (all with { Phase = "" }).As(8) is { Taken: false });
        Check("co-op is as it was", (FightView.None with { Phase = "Over", Base = "Home", Note = "hi" }).As(3) is { Taken: false, Base: "Home", Note: "hi" });
    }
}
