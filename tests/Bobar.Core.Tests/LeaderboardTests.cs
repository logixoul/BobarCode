using Bobar.Core.Model;
using Bobar.Core.State;

namespace Bobar.Core.Tests;

public class LeaderboardTests
{
    private static ReviewerConfig Cfg(string model, string effort = "high", string kind = ReviewerKinds.Pi, bool incremental = false)
        => new() { Kind = kind, Provider = kind == ReviewerKinds.Pi ? "cc" : null, Model = model, Thinking = kind == ReviewerKinds.Pi ? effort : null, Effort = kind == ReviewerKinds.Claude ? effort : null, Incremental = incremental };

    private static int _n;

    /// <summary>A finished parallel run: per lane (config, usefulness, seconds, cost).</summary>
    private static RunState Run(params (ReviewerConfig Cfg, int? Use, double Sec, double? Cost)[] lanes) => Run(Outcome.Clean, lanes);

    private static RunState Run(Outcome outcome, params (ReviewerConfig Cfg, int? Use, double Sec, double? Cost)[] lanes)
    {
        var t = DateTimeOffset.Parse("2026-12-01T10:00:00Z");
        var ids = lanes.Select((_, i) => LaneIds.Letter(i)).ToList();
        var events = new List<RunEvent>
        {
            new RunStarted { T = t, Repo = "r", Reviewer = "x", ReviewerConfig = lanes[0].Cfg, MaxRounds = 5,
                Lanes = lanes.Select((l, i) => new Lane { Id = ids[i], Shorthand = $"s{i}", Spec = $"s{i}", Config = l.Cfg }).ToList() },
            new ReviewRequested { T = t, Round = 1, Lanes = ids },
        };
        for (var i = 0; i < lanes.Length; i++)
            events.Add(new ReviewReceived { T = t, Round = 1, Lane = ids[i], DurationMs = (long)(lanes[i].Sec * 1000), CostUsd = lanes[i].Cost });
        events.Add(new RunFinished { T = t, Outcome = outcome });
        if (lanes.Any(l => l.Use is not null))
            events.Add(new HindsightSubmitted
            {
                T = t,
                Usefulness = 5,
                Lanes = lanes.Select((l, i) => (l, i)).Where(x => x.l.Use is not null).ToDictionary(x => ids[x.i], x => new LaneScore { Usefulness = x.l.Use!.Value }),
            });
        return RunState.Fold($"run-{Interlocked.Increment(ref _n)}", events);
    }

    private static AxisRanking Axis(LeaderboardModel m, string name) => m.Axes.Single(a => a.Name == name);

    [Fact]
    public void Identity_is_provider_model_effort_tier_and_incremental_not_shorthand()
    {
        Assert.Equal("cc/m1 @ high", Cfg("m1").Identity);
        Assert.Equal("cc/m1 @ low (incremental)", Cfg("m1", "low", incremental: true).Identity);
        Assert.Equal("anthropic/opus @ medium", Cfg("opus", "medium", ReviewerKinds.Claude).Identity);
        Assert.Equal("cc/m1 @ high (flex)", new ReviewerConfig { Provider = "cc", Model = "m1", Thinking = "high", ServiceTier = "flex" }.Identity);
    }

    [Fact]
    public void One_run_ranks_by_its_differences()
    {
        var a = Cfg("ds");
        var b = Cfg("sol", "medium");
        var m = Leaderboard.Build([Run((a, 7, 50, 0.23), (b, 9, 80, 0.31))]);
        Assert.Equal(1, m.Runs);
        var str = Axis(m, Leaderboard.Strength);
        Assert.Equal(["cc/sol @ medium", "cc/ds @ high"], str.Entries.Select(e => e.Reviewer));
        Assert.Equal(1.0, str.Entries[0].Score, 6);
        Assert.Equal(-1.0, str.Entries[1].Score, 6);
        // One comparison is not enough to call it: both stay in tier 1.
        Assert.All(str.Entries, e => Assert.Equal(1, e.Tier));
        var time = Axis(m, Leaderboard.Time);
        Assert.Equal("cc/ds @ high", time.Entries[0].Reviewer);
        Assert.Equal(Math.Log(50.0 / 80) / 2, time.Entries[0].Score, 6);
        // ds is faster and cheaper, sol stronger: neither dominates the other.
        Assert.Single(m.Pareto);
        Assert.Equal(2, m.Pareto[0].Count);
    }

    [Fact]
    public void Repeated_clear_wins_become_an_order_and_chain_through_common_opponents()
    {
        var a = Cfg("a");
        var b = Cfg("b");
        var c = Cfg("c");
        var runs = new List<RunState>();
        for (var i = 0; i < 6; i++)
        {
            runs.Add(Run((a, 9, 30, 0.1), (b, 6, 60, 0.2)));
            runs.Add(Run((b, 6, 60, 0.2), (c, 3, 120, 0.4)));
        }
        var m = Leaderboard.Build(runs);
        var str = Axis(m, Leaderboard.Strength);
        Assert.Equal(["cc/a @ high", "cc/b @ high", "cc/c @ high"], str.Entries.Select(e => e.Reviewer));
        Assert.Equal([1, 2, 3], str.Entries.Select(e => e.Tier));
        // a never met c, but beats it through b.
        Assert.Contains("cc/c @ high", str.Entries[0].Beats);
        Assert.Equal(6, str.Entries[0].Runs);
        Assert.Equal(12, str.Entries[1].Runs);
        // a is best on every axis, then b, then c.
        Assert.Equal([["cc/a @ high"], ["cc/b @ high"], ["cc/c @ high"]], m.Pareto.Select(l => l.ToList()));
    }

    [Fact]
    public void Efforts_count_as_separate_reviewers()
    {
        var m = Leaderboard.Build([Run((Cfg("sol", "low"), 5, 40, 0.1), (Cfg("sol", "high"), 8, 90, 0.3))]);
        Assert.Equal(2, Axis(m, Leaderboard.Strength).Entries.Count);
    }

    [Fact]
    public void Reviewers_never_compared_are_in_separate_groups()
    {
        var m = Leaderboard.Build([Run((Cfg("a"), 8, 30, 0.1), (Cfg("b"), 6, 60, 0.2)), Run((Cfg("c"), 8, 30, 0.1), (Cfg("d"), 6, 60, 0.2))]);
        var str = Axis(m, Leaderboard.Strength);
        Assert.Equal(2, str.Groups);
        Assert.Equal(2, str.Entries.Select(e => e.Group).Distinct().Count());
        Assert.All(str.Entries, e => Assert.DoesNotContain(e.Beats, x => str.Entries.Single(y => y.Reviewer == x).Group != e.Group));
    }

    [Fact]
    public void Subscription_and_unrated_lanes_leave_their_axes_out()
    {
        var opus = Cfg("opus", "medium", ReviewerKinds.Claude);
        var m = Leaderboard.Build([Run((opus, 8, 30, 0), (Cfg("b"), null, 60, 0.2))]);
        Assert.Empty(Axis(m, Leaderboard.Strength).Entries);
        Assert.Empty(Axis(m, Leaderboard.Cost).Entries);
        Assert.Equal(2, Axis(m, Leaderboard.Time).Entries.Count);
        Assert.Empty(m.Pareto);
        Assert.Equal(2, m.Incomplete.Count);
    }

    [Fact]
    public void Error_runs_count_for_strength_only_and_cancelled_runs_not_at_all()
    {
        var a = Cfg("a");
        var b = Cfg("b");
        var m = Leaderboard.Build([Run(Outcome.Error, (a, 8, 30, 0.1), (b, 6, 60, 0.2)), Run(Outcome.Cancelled, (a, 8, 30, 0.1), (b, 6, 60, 0.2))]);
        Assert.Equal(1, m.Runs);
        Assert.Equal(2, Axis(m, Leaderboard.Strength).Entries.Count);
        Assert.Empty(Axis(m, Leaderboard.Time).Entries);
    }

    [Fact]
    public void Single_reviewer_runs_are_not_on_the_leaderboard()
    {
        var t = DateTimeOffset.Now;
        var s = RunState.Fold("x", [
            new RunStarted { T = t, Reviewer = "a", ReviewerConfig = Cfg("a") },
            new ReviewRequested { T = t, Round = 1 },
            new ReviewReceived { T = t, Round = 1, DurationMs = 1000, CostUsd = 0.1 },
            new RunFinished { T = t, Outcome = Outcome.Clean },
            new HindsightSubmitted { T = t, Usefulness = 7 },
        ]);
        Assert.Equal(0, Leaderboard.Build([s]).Runs);
    }

    [Fact]
    public void Reviewer_stats_count_each_lane_as_a_run_of_its_reviewer()
    {
        var stats = ReviewerStats.Build([Run((Cfg("a"), 8, 30, 0.1), (Cfg("b"), 6, 60, 0.2))]);
        Assert.Equal(["s0", "s1"], stats.Select(r => r.Reviewer).Order());
        var s0 = stats.Single(r => r.Reviewer == "s0");
        Assert.Equal(1, s0.Runs);
        Assert.Equal(8, s0.Usefulness);
        Assert.Equal("0m30s", s0.TimePerRun);
    }
}
