using Bobar.Core.IO;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.Runs;
using static Bobar.Core.Tests.F;

namespace Bobar.Core.Tests;

/// <summary>Incremental reviewers (`incremental: true`): findings returned in batches, the session resumed for each next batch.</summary>
public class IncrementalTests
{
    private static TestEnv Env(params (int Round, FakeStep[] Steps)[] rounds)
    {
        var env = new TestEnv(rounds.ToDictionary(r => r.Round, r => (IEnumerable<FakeStep>)r.Steps));
        env.EditConfig(c => c.Reviewers["fake"] = new ReviewerConfig { Kind = ReviewerKinds.Fake, Model = "fake", Incremental = true });
        return env;
    }

    private static FakeStep Batch(int tokens, params object[] findings) => Out(findings) with { Usage = new TokenUsage { Input = tokens } };

    [Fact]
    public async Task Batches_stream_until_an_empty_one_in_one_session()
    {
        using var env = Env((1, [Batch(10, Finding("bug", "A")), Batch(20, Finding("risk", "B"), Finding("nit", "C")), Batch(5)]));
        string? dir = null;
        env.Fake.OnCall = c => dir ??= c.RepoDir;

        var r = await env.Start();
        Assert.Equal("findings", r.Status);
        var run = env.Run(r);
        Assert.Equal(run.Snapshot, dir);

        Assert.Equal(3, env.Fake.Calls.Count);
        Assert.Equal([null, "fake-session-1", "fake-session-1"], env.Fake.ResumeIds);
        Assert.Contains("One finding at a time", env.Fake.Calls[0].Prompt);
        Assert.DoesNotContain("report_finding", env.Fake.Calls[0].Prompt);
        Assert.StartsWith("Recorded: R1.1 (A).", env.Fake.Calls[1].Prompt);
        Assert.StartsWith("Recorded: R1.2 (B), R1.3 (C).", env.Fake.Calls[2].Prompt);

        var lines = File.ReadAllLines(run.Round(1).Findings);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("{\"id\":\"R1.1\",\"severity\":\"bug\",\"title\":\"A\"", lines[0]);
        var review = RunReader.LoadRound(run, 1).Review!;
        Assert.Equal(["R1.1", "R1.2", "R1.3"], review.Findings.Select(f => f.Id));
        Assert.Equal(["A", "B", "C"], review.Findings.Select(f => f.Title));

        var received = EventLog.Read(run).OfType<ReviewReceived>().Single();
        Assert.Equal(35, received.Usage.Input);
        Assert.Equal("fake-session-1", received.SessionId);
        Assert.False(received.Repaired);
    }

    [Fact]
    public async Task An_empty_first_batch_is_a_clean_round()
    {
        using var env = Env((1, [Out()]));
        Assert.Equal("done", (await env.Start()).Status);
        Assert.Single(env.Fake.Calls);
    }

    [Fact]
    public async Task An_invalid_batch_gets_one_repair_turn_in_the_session()
    {
        using var env = Env((1, [FakeStep.Json("not json"), Out(Finding("bug", "A")), Out()]));
        var r = await env.Start();
        Assert.Equal("findings", r.Status);
        Assert.Equal(3, env.Fake.Calls.Count);
        Assert.Contains("not valid", env.Fake.Calls[1].Prompt);
        Assert.Equal("fake-session-1", env.Fake.ResumeIds[1]);
        Assert.Equal(["R1.1"], RunReader.LoadRound(env.Run(r), 1).Review!.Findings.Select(f => f.Id));
    }

    [Fact]
    public async Task The_fake_reviewers_default_round_ends()
    {
        using var env = Env();
        var r = await env.Start();
        Assert.Equal("findings", r.Status);
        Assert.Equal(2, env.Fake.Calls.Count);
        Assert.Equal(2, RunReader.LoadRound(env.Run(r), 1).Review!.Findings.Count);
    }

    [Fact]
    public async Task A_transient_retry_in_round_two_carries_on_from_the_last_good_turn()
    {
        using var env = Env(
            (1, [Out(Finding("bug", "A")), Out()]),
            (2, [Batch(10, Finding("bug", "B")), FakeStep.Error("overloaded", transient: true), Batch(5)]));
        var r1 = await env.Start();
        var r2 = await env.Next(r1, Resp(("R1.1", "fix")));
        Assert.Equal("findings", r2.Status);
        var run = env.Run(r2);

        // Round 2: the first turn, the failed "next" turn, then the same "next" prompt again (not the round's prompt).
        var calls = env.Fake.Calls.Where(c => c.Round == 2).Select(c => c.Prompt).ToList();
        Assert.Equal(3, calls.Count);
        Assert.StartsWith("Recorded: R2.1 (B).", calls[1]);
        Assert.Equal(calls[1], calls[2]);
        Assert.Equal(["fake-session-1", "fake-session-1", "fake-session-1"], env.Fake.ResumeIds.Skip(2));

        Assert.Single(EventLog.Read(run).OfType<ReviewerRetry>());
        Assert.Single(File.ReadAllLines(run.Round(2).Findings));
        Assert.Equal(["R2.1"], RunReader.LoadRound(run, 2).Review!.Findings.Select(f => f.Id));
        Assert.Equal(15, EventLog.Read(run).OfType<ReviewReceived>().Last().Usage.Input);
    }

    [Fact]
    public async Task Round_two_resumes_the_session_and_keeps_previous_ids()
    {
        using var env = Env(
            (1, [Out(Finding("bug", "A")), Out()]),
            (2, [Out(Finding("bug", "A again", previousId: "R1.1")), Out()]));
        var r1 = await env.Start();
        var r2 = await env.Next(r1, Resp(("R1.1", "reject")));
        Assert.Equal("findings", r2.Status);
        Assert.Equal("fake-session-1", env.Fake.ResumeIds[2]);
        Assert.Contains("One finding at a time", env.Fake.Calls[2].Prompt);
        var f = Assert.Single(RunReader.LoadRound(env.Run(r2), 2).Review!.Findings);
        Assert.Equal(("R2.1", "R1.1", FindingOrigin.Maintained), (f.Id, f.PreviousId, f.Origin));
    }
}
