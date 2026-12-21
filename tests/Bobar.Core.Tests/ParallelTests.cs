using Bobar.Core.IO;
using Bobar.Core.Loop;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.Runs;
using Bobar.Core.State;
using static Bobar.Core.Tests.F;

namespace Bobar.Core.Tests;

/// <summary>Several reviewers in parallel in one run (§5, lanes).</summary>
public class ParallelTests
{
    private static Dictionary<int, IEnumerable<FakeStep>> Script(params (int Round, FakeStep[] Steps)[] rounds)
        => rounds.ToDictionary(r => r.Round, r => (IEnumerable<FakeStep>)r.Steps);

    private static TestEnv Env(Dictionary<int, IEnumerable<FakeStep>> a, Dictionary<int, IEnumerable<FakeStep>> b, int maxRounds = 5)
        => new(maxRounds: maxRounds, discussers: new Dictionary<string, Dictionary<int, IEnumerable<FakeStep>>?> { ["ra"] = a, ["rb"] = b });

    private static Task<CommandResult> Start(TestEnv env, string reviewers = "ra,rb")
        => env.Engine.StartAsync(reviewers, "Changed line 2.", env.Repo.Dir, CancellationToken.None);

    private static RunState State(TestEnv env, CommandResult r) => RunReader.LoadState(env.Run(r));

    [Fact]
    public async Task Lanes_review_in_parallel_with_their_own_ids_and_files()
    {
        using var env = Env(Script((1, [Out(Finding("bug", "A1"))])), Script((1, [Out(Finding("risk", "B1"), Finding("nit", "B2"))])));
        var r = await Start(env);
        Assert.Equal("findings", r.Status);
        var s = State(env, r);
        Assert.True(s.IsMulti);
        Assert.Equal(["a", "b"], s.Lanes);
        Assert.Equal("ra, rb", s.Started!.Reviewer);
        var run = env.Run(r);
        foreach (var lane in new[] { "a", "b" })
        {
            Assert.True(File.Exists(run.Round(1, lane).Review), lane);
            Assert.True(File.Exists(run.Round(1, lane).Prompt), lane);
        }
        Assert.False(File.Exists(run.Round(1).Review));
        var review = RunReader.LoadRound(run, 1).Review!;
        Assert.Equal(["R1a.1", "R1b.1", "R1b.2"], review.Findings.Select(f => f.Id));
        Assert.Equal(3, s.CurrentRound!.Review!.Counts.Total);
        Assert.Equal(RunPhase.WaitingForAuthor, s.Phase);
        Assert.Contains("### Reviewer a · ra (fake): 1 finding", r.Body);
        Assert.Contains("### Reviewer b · rb (fake): 2 findings", r.Body);
        Assert.Contains("#### R1b.2 [nit] B2", r.Body);
        Assert.Contains("\"id\": \"R1a.1\"", r.Body);
        Assert.Contains("Requesting reviews from a · ra, b · rb…", env.Progress.ToString());
    }

    [Fact]
    public async Task Each_lane_follows_the_stop_rules_on_its_own()
    {
        // a: fixed in round 1, clean in round 2. b: maintains the finding the author rejected, then is deadlocked.
        using var env = Env(
            Script((1, [Out(Finding("bug", "A1"))]), (2, [Out()])),
            Script((1, [Out(Finding("risk", "B1"), Finding("nit", "B2"))]), (2, [Out(Finding("risk", "B1", "R1b.1"))])));
        var r1 = await Start(env);
        var r2 = await env.Next(r1, Resp(("R1a.1", "fix"), ("R1b.1", "reject"), ("R1b.2", "fix")));
        Assert.Equal("findings", r2.Status);
        var s = State(env, r2);
        Assert.Equal(["a", "b"], s.Rounds[1].Lanes);
        Assert.Equal(["R2b.1"], RunReader.LoadRound(env.Run(r1), 2).Review!.Findings.Select(f => f.Id));
        Assert.Equal(FindingOrigin.Maintained, RunReader.LoadRound(env.Run(r1), 2).Review!.Findings[0].Origin);
        Assert.Contains("### Reviewer a · ra (fake): no findings, so it is done", r2.Body);
        // Each lane resumed its own session and saw only its own history.
        Assert.Equal([null, "fake-session-1"], env.Fakes["rb"].ResumeIds);
        var history = File.ReadAllText(env.Run(r1).Round(2, "b").History);
        Assert.Contains("R1b.1", history);
        Assert.DoesNotContain("R1a.1", history);

        var r3 = await env.Next(r2, Resp(("R2b.1", "reject")));
        Assert.Equal("awaiting_decisions", r3.Status);
        var aw = State(env, r3).Awaiting!;
        Assert.Equal(AwaitReason.Deadlock, aw.Reason);
        Assert.Equal(["R2b.1"], aw.Ids);
    }

    [Fact]
    public async Task A_deadlocked_lane_waits_for_the_others_and_its_rejects_go_to_the_user()
    {
        // b deadlocks in round 2 while a goes on to round 3, where it comes back clean.
        using var env = Env(
            Script((1, [Out(Finding("bug", "A1"))]), (2, [Out(Finding("bug", "A2"))]), (3, [Out()])),
            Script((1, [Out(Finding("risk", "B1"))]), (2, [Out(Finding("risk", "B1", "R1b.1"))])));
        var r1 = await Start(env);
        var r2 = await env.Next(r1, Resp(("R1a.1", "fix"), ("R1b.1", "reject")));
        var r3 = await env.Next(r2, Resp(("R2a.1", "fix"), ("R2b.1", "reject")));
        Assert.Equal("awaiting_decisions", r3.Status);
        var s = State(env, r3);
        Assert.Equal(["a"], s.Rounds[2].Lanes);
        Assert.Equal(AwaitReason.Deadlock, s.Awaiting!.Reason);
        Assert.Equal(["R2b.1"], s.Awaiting.Ids);
        Assert.Equal(3, s.Awaiting.Round);
    }

    [Fact]
    public async Task Every_lane_clean_ends_the_run_clean()
    {
        using var env = Env(Script((1, [Out(Finding("bug", "A1"))]), (2, [Out()])), Script((1, [Out()])));
        var r1 = await Start(env);
        Assert.Contains("no findings, so it is done", r1.Body);
        var r2 = await env.Next(r1, Resp(("R1a.1", "fix")));
        Assert.Equal("done", r2.Status);
        var s = State(env, r2);
        Assert.Equal(Outcome.Clean, s.Finished!.Outcome);
        Assert.Equal(["a"], s.Rounds[1].Lanes);
        Assert.Contains("Every reviewer came back clean. Done.", env.Progress.ToString());
    }

    [Fact]
    public async Task Cap_with_a_lane_that_would_go_on()
    {
        using var env = Env(Script((1, [Out(Finding("bug", "A1"))])), Script((1, [Out(Finding("nit", "B1"))])), maxRounds: 1);
        var r1 = await Start(env);
        var r2 = await env.Next(r1, Resp(("R1a.1", "fix"), ("R1b.1", "reject")));
        Assert.Equal("awaiting_decisions", r2.Status);
        var aw = State(env, r2).Awaiting!;
        Assert.Equal(AwaitReason.Cap, aw.Reason);
        Assert.Equal(["R1b.1"], aw.Ids);
    }

    [Fact]
    public async Task A_failing_reviewer_drops_out_and_the_run_goes_on()
    {
        using var env = Env(Script((1, [FakeStep.Error("boom")])), Script((1, [Out(Finding("bug", "B1"))])));
        var r1 = await Start(env);
        Assert.Equal("findings", r1.Status);
        var s = State(env, r1);
        Assert.Single(s.Rounds[0].Dropped);
        Assert.Equal("a", s.Rounds[0].Dropped[0].Lane);
        Assert.Contains("### Reviewer a · ra (fake): dropped out", r1.Body);
        Assert.Contains("a · ra dropped out in round 1", env.Progress.ToString());
        Assert.Equal(["R1b.1"], RunReader.LoadRound(env.Run(r1), 1).Review!.Findings.Select(f => f.Id));
    }

    [Fact]
    public async Task Every_reviewer_failing_is_an_error()
    {
        using var env = Env(Script((1, [FakeStep.Error("boom")])), Script((1, [FakeStep.Error("bang")])));
        var r1 = await Start(env);
        Assert.Equal("error", r1.Status);
        Assert.Contains("every reviewer failed in round 1", State(env, r1).Finished!.Message);
    }

    [Fact]
    public async Task Hindsight_rates_every_reviewer()
    {
        using var env = Env(Script((1, [Out(Finding("bug", "A1"))]), (2, [Out()])), Script((1, [Out(Finding("nit", "B1"))]), (2, [Out()])));
        var r1 = await Start(env);
        var r2 = await env.Next(r1, Resp(("R1a.1", "fix"), ("R1b.1", "fix")));
        Assert.Equal("done", r2.Status);
        Assert.Contains("\"reviewers\": [{\"lane\": \"a\"", r2.Body);
        Assert.Contains("as if it had been the only reviewer", r2.Body);

        var missing = env.Engine.Hindsight(r1.RunId!, """{"usefulness": 7, "notes": "Fine."}""");
        Assert.Equal("invalid_hindsight", missing.Status);
        Assert.Contains("reviewers must be an array", missing.Body);

        var partial = env.Engine.Hindsight(r1.RunId!, """{"usefulness": 7, "notes": "Fine.", "reviewers": [{"lane": "a", "usefulness": 7, "reason": "Caught it."}]}""");
        Assert.Equal("invalid_hindsight", partial.Status);
        Assert.Contains("missing: \"b\"", partial.Body);

        var ok = env.Engine.Hindsight(r1.RunId!, """
            {"usefulness": 7, "notes": "Fine.",
             "acceptedWrongly": [{"id": "R1b.1", "why": "Churn."}],
             "reviewers": [{"lane": "b", "usefulness": 3, "reason": "Only a nit."}, {"lane": "a", "usefulness": 7, "reason": "Caught it."}]}
            """);
        Assert.Equal("hindsight_saved", ok.Status);
        Assert.Contains("a · ra 7/10", ok.Body);
        var h = State(env, r1).Hindsight!;
        Assert.Equal(7, h.Lanes!["a"].Usefulness);
        Assert.Equal(3, h.Lanes["b"].Usefulness);
        Assert.Equal(1, h.Lanes["b"].AcceptedWrongly);
        Assert.Equal(0, h.Lanes["a"].AcceptedWrongly);
        Assert.Equal(["a", "b"], RunReader.LoadHindsight(env.Run(r1))!.Reviewers!.Select(x => x.Lane));
    }

    [Fact]
    public async Task Author_responses_are_tallied_per_lane()
    {
        using var env = Env(Script((1, [Out(Finding("bug", "A1"), Finding("bug", "A2"))]), (2, [Out()])), Script((1, [Out(Finding("nit", "B1"))]), (2, [Out()])));
        var r1 = await Start(env);
        await env.Next(r1, Resp(("R1a.1", "fix"), ("R1a.2", "reject"), ("R1b.1", "fix")));
        var tally = State(env, r1).Rounds[0].Response!.Lanes!;
        Assert.Equal(1, tally["a"].Fix);
        Assert.Equal(1, tally["a"].Rejected);
        Assert.Equal(1, tally["b"].Fix);
    }

    [Fact]
    public async Task Start_refuses_a_reviewer_named_twice()
    {
        using var env = Env(Script(), Script());
        var r = await Start(env, "ra,ra");
        Assert.Equal("error", r.Status);
        Assert.Contains("named twice", r.Body);
    }

    [Fact]
    public async Task Streaming_lanes_share_a_snapshot_and_stream_to_their_own_files()
    {
        using var env = Env(Script(), Script());
        env.Fakes["ra"] = new FakeReviewer(Script((1, [Out(Finding("bug", "A1"))])), streams: true);
        env.Fakes["rb"] = new FakeReviewer(Script((1, [Out(Finding("nit", "B1"))])), streams: true);
        var dirs = new List<string>();
        env.Fakes["ra"].OnCall = c => dirs.Add(c.RepoDir);
        var r1 = await Start(env);
        Assert.Equal("findings", r1.Status);
        var run = env.Run(r1);
        Assert.Contains("R1a.1", File.ReadAllText(run.Round(1, "a").Findings));
        Assert.Contains("R1b.1", File.ReadAllText(run.Round(1, "b").Findings));
        Assert.Equal(run.Snapshot, dirs.Single());
        Assert.False(Directory.Exists(run.Snapshot));

        var output = new StringWriter();
        Assert.Equal(0, await env.Engine.StreamAsync(r1.RunId, 1, env.Repo.Dir, output, CancellationToken.None));
        Assert.Contains("### R1a.1 [bug] A1", output.ToString());
        Assert.Contains("### R1b.1 [nit] B1", output.ToString());

        var v = env.Engine.Verdicts(r1.RunId!, ["R1a.1"], ["R1b.1"]);
        Assert.Equal("verdicts_saved", v.Status);
    }

    [Fact]
    public void Lane_ids_parse_and_sort()
    {
        Assert.Equal("a", LaneIds.Of("R2a.3"));
        Assert.Null(LaneIds.Of("R2.3"));
        Assert.Null(LaneIds.Of("E.3"));
        string[] ids = ["R2b.1", "R1b.10", "R1a.2", "R1b.2", "R2a.1"];
        Assert.Equal(["R1a.2", "R1b.2", "R1b.10", "R2a.1", "R2b.1"], ids.Order(IdComparer.Instance));
    }

    [Fact]
    public async Task Single_reviewer_runs_keep_their_layout()
    {
        using var env = new TestEnv(Script((1, [Out(Finding("bug", "A"))])));
        var r = await env.Start();
        var s = State(env, r);
        Assert.False(s.IsMulti);
        Assert.Empty(s.Lanes);
        Assert.True(File.Exists(env.Run(r).Round(1).Review));
        Assert.DoesNotContain(EventLog.Read(env.Run(r)), e => e is ReviewRequested { Lanes: not null });
    }
}
