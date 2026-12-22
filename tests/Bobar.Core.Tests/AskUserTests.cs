using System.Text.Json;
using Bobar.Core.IO;
using Bobar.Core.Loop;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.Runs;
using Bobar.Core.State;
using static Bobar.Core.Tests.F;

namespace Bobar.Core.Tests;

/// <summary>§5a: findings the user decides (`askUser`, `ask`), answered during the loop.</summary>
public class AskUserTests
{
    private static StoredFinding Sf(string id, FindingOrigin o = FindingOrigin.New) => new() { Id = id, Origin = o };
    private static AuthorResponseItem R(string id, AuthorAction a) => new() { Id = id, Action = a, Reasoning = "x" };
    private static Dictionary<int, IEnumerable<FakeStep>> Script(params (int Round, FakeStep[] Steps)[] rounds) => rounds.ToDictionary(r => r.Round, r => (IEnumerable<FakeStep>)r.Steps);
    private static object Flagged(string title) => new { severity = "design", title, explanation = "Changes a public API.", refs = Array.Empty<string>(), askUser = true };
    private static RunState State(TestEnv env, CommandResult r) => RunReader.LoadState(env.Run(r));
    private static string Answer(string id, string action, string reasoning = "The user's call: it renames a public method.")
        => JsonSerializer.Serialize(new { id, action, reasoning });
    private static string Resp(params string[] items) => $$"""{"responses": [{{string.Join(",", items)}}]}""";

    private static string? SubmitAnswer(TestEnv env, string runId, string id, UserDecision d, string? comment = null)
        => RunActions.SubmitAnswer(env.Paths.Run(runId), new UserAnswer { T = DateTimeOffset.Now, Id = id, Decision = d, Comment = comment }, Redactor.None);

    // ── §5 with asks ──

    [Fact]
    public void Asked_findings_sit_out_the_deadlock_check()
        => Assert.Equal((AfterResponse.AwaitDecisions, AwaitReason.Deadlock),
            LoopRules.Decide(2, 5, [Sf("R2.1", FindingOrigin.Maintained), Sf("R2.2")], [R("R2.1", AuthorAction.Reject), R("R2.2", AuthorAction.Ask)], pendingQuestions: 1));

    [Fact]
    public void Only_asks_with_an_open_question_await_decisions()
        => Assert.Equal((AfterResponse.AwaitDecisions, AwaitReason.Questions),
            LoopRules.Decide(1, 5, [Sf("R1.1")], [R("R1.1", AuthorAction.Ask)], pendingQuestions: 1));

    [Fact]
    public void Only_asks_all_answered_is_settled()
        => Assert.Equal((AfterResponse.DoneSettled, null), LoopRules.Decide(1, 5, [Sf("R1.1")], [R("R1.1", AuthorAction.Ask)]));

    [Fact]
    public void A_user_fix_handed_over_with_the_round_gets_another_round()
        => Assert.Equal((AfterResponse.NextRound, null),
            LoopRules.Decide(2, 5, [Sf("R2.1", FindingOrigin.Maintained)], [R("R2.1", AuthorAction.Reject)], userFixes: 1));

    [Fact]
    public void Cap_with_an_open_question_awaits_decisions()
        => Assert.Equal((AfterResponse.AwaitDecisions, AwaitReason.Cap),
            LoopRules.Decide(5, 5, [Sf("R5.1")], [R("R5.1", AuthorAction.Fix)], pendingQuestions: 1));

    // ── validation ──

    [Fact]
    public void A_flagged_finding_cant_be_fixed_and_an_ask_needs_reasoning()
    {
        var flagged = new HashSet<string> { "R1.1" };
        var v = Validation.Response(Resp(Answer("R1.1", "fix"), Answer("R1.2", "ask", "")), ["R1.1", "R1.2"], flagged);
        Assert.False(v.Ok);
        Assert.Contains("flagged this finding askUser", v.ErrorText);
        Assert.Contains("an ask needs a reasoning", v.ErrorText);
        Assert.True(Validation.Response(Resp(Answer("R1.1", "ask"), Answer("R1.2", "ask")), ["R1.1", "R1.2"], flagged).Ok);
        Assert.True(Validation.Response(Resp(Answer("R1.1", "reject"), Answer("R1.2", "fix")), ["R1.1", "R1.2"], flagged).Ok);
    }

    [Fact]
    public void An_exploration_cant_ask()
        => Assert.False(Validation.ExploreResponse("""{"responses":[{"id":"E.1","action":"ask","reasoning":"r"}]}""", ["E.1"]).Ok);

    [Fact]
    public void The_reviewer_flag_is_parsed_and_must_be_a_bool()
    {
        var ok = Validation.Review(Validation.ParseModelJson("""{"findings":[{"severity":"nit","title":"t","explanation":"e","askUser":true}]}"""), new HashSet<string>());
        Assert.True(ok.Value![0].AskUser);
        var bad = Validation.Review(Validation.ParseModelJson("""{"findings":[{"severity":"nit","title":"t","explanation":"e","askUser":"yes"}]}"""), new HashSet<string>());
        Assert.Contains("askUser must be true or false", bad.ErrorText);
    }

    [Fact]
    public void The_prompt_allows_the_flag_only_with_user_instructions()
    {
        PromptBuilder.Inputs In(string instructions) => new(1, "repo", "desc", "diff.patch", null, null, [], PromptBuilder.OutputStyle.Json, Instructions: instructions);
        var with = PromptBuilder.Build(In("Ask me about public API changes."));
        Assert.Contains("\"askUser\": true", with);
        Assert.Contains("only for the kinds of findings these instructions name", with);
        Assert.DoesNotContain("askUser", PromptBuilder.Build(In("")));
    }

    // ── the loop ──

    [Fact]
    public async Task An_answer_given_during_the_loop_reaches_the_author_and_the_reviewer()
    {
        using var env = new TestEnv(Script(
            (1, [Out(Flagged("Rename Foo.Bar"), Finding("bug", "Off by one"))]),
            (2, [Out(Finding("bug", "Off by one", "R1.2"))]),
            (3, [Out()])), instructions: "Ask me about public API changes.");
        var r1 = await env.Start();
        Assert.Contains("(askUser: the reviewer wants the user to decide)", r1.Body);

        var bad = await env.Next(r1, Resp(Answer("R1.1", "fix", "Fixed."), Answer("R1.2", "fix", "Fixed.")));
        Assert.Equal("invalid_response", bad.Status);

        // The user answers while round 2 is being reviewed.
        string? answerErr = "not called";
        env.Fake.OnCall = c => { if (c.Round == 2) answerErr = SubmitAnswer(env, r1.RunId!, "R1.1", UserDecision.Fix, "Keep the old name as an alias."); };
        var r2 = await env.Next(r1, Resp(Answer("R1.1", "ask"), Answer("R1.2", "reject", "Not off by one: the loop is inclusive.")));
        Assert.Null(answerErr);
        Assert.Equal("findings", r2.Status);
        Assert.Single(env.Notifications);
        Assert.Contains("Rename Foo.Bar", env.Notifications[0].Text);
        Assert.StartsWith("## The user answered your questions", r2.Body);
        Assert.Contains("R1.1 [design] Rename Foo.Bar: FIX IT", r2.Body);
        Assert.Contains("Keep the old name as an alias.", r2.Body);
        var history = RunFiles.ReadShared(env.Run(r1).Round(2).History)!;
        Assert.Contains("**Author: asked the user to decide.**", history);

        var s = State(env, r1);
        Assert.Equal(["R1.1"], Assert.Single(s.Delivered).Fix);
        Assert.Equal(1, s.Rounds[0].Response!.Asked);
        Assert.Contains("Author will fix none; rejects 1; asks you about 1.", Summary.Lines(s));

        // Round 2 only maintains a rejected finding, which would be a deadlock, but the author applied the user's fix
        // with it: round 3 checks that.
        var r3 = await env.Next(r2, Resp(Answer("R2.1", "reject", "Still not off by one.")));
        Assert.Equal("done", r3.Status);
        Assert.Equal(3, State(env, r1).Rounds.Count);
        Assert.Contains("**User: fix it.** Keep the old name as an alias.", RunFiles.ReadShared(env.Run(r1).Round(3).History)!);
    }

    [Fact]
    public async Task Unanswered_questions_go_to_the_decisions_panel_when_the_loop_ends()
    {
        using var env = new TestEnv(Script((1, [Out(Finding("design", "Rename it"))])));
        var r1 = await env.Start();
        var r2 = await env.Next(r1, Resp(Answer("R1.1", "ask")));
        Assert.Equal("awaiting_decisions", r2.Status);
        var aw = State(env, r1).Awaiting!;
        Assert.Equal(AwaitReason.Questions, aw.Reason);
        Assert.Equal(["R1.1"], aw.Ids);
        Assert.Equal(["R1.1"], aw.Asked);
        Assert.NotNull(SubmitAnswer(env, r1.RunId!, "R1.1", UserDecision.Fix)); // too late: the panel decides it now

        var wait = env.Engine.WaitAsync(r1.RunId!, CancellationToken.None);
        Assert.Null(await RunActions.SubmitDecisionsAsync(env.Run(r1), new DecisionsFile { Decisions = [new DecisionItem { Id = "R1.1", Decision = UserDecision.Dismiss }] },
            Redactor.None, TimeProvider.System));
        var r3 = await wait.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("decided", r3.Status);
        Assert.Contains("DON'T FIX (you asked", r3.Body);
    }

    [Fact]
    public void A_clean_review_with_an_open_question_awaits_decisions()
    {
        Assert.Equal(AfterReview.AwaitQuestions, LoopRules.AfterReview(0, pendingQuestions: 1));
        Assert.Equal(AfterReview.DoneClean, LoopRules.AfterReview(0));
        Assert.Equal(AfterReview.Respond, LoopRules.AfterReview(2, pendingQuestions: 1));
    }

    [Fact]
    public async Task An_open_question_goes_to_the_decisions_panel_when_the_next_review_is_clean()
    {
        using var env = new TestEnv(Script(
            (1, [Out(Finding("design", "Rename it"), Finding("bug", "Off by one"))]),
            (2, [Out()])));
        var r1 = await env.Start();
        var r2 = await env.Next(r1, Resp(Answer("R1.1", "ask"), Answer("R1.2", "fix", "Fixed.")));
        Assert.Equal("awaiting_decisions", r2.Status);
        var aw = State(env, r1).Awaiting!;
        Assert.Equal((2, AwaitReason.Questions), (aw.Round, aw.Reason));
        Assert.Equal(["R1.1"], aw.Ids);
        Assert.Equal(["R1.1"], aw.Asked);
        Assert.Null(State(env, r1).Finished);

        var wait = env.Engine.WaitAsync(r1.RunId!, CancellationToken.None);
        Assert.Null(await RunActions.SubmitDecisionsAsync(env.Run(r1), new DecisionsFile { Decisions = [new DecisionItem { Id = "R1.1", Decision = UserDecision.Fix, Comment = "Call it Baz." }] },
            Redactor.None, TimeProvider.System));
        var r3 = await wait.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("decided", r3.Status);
        Assert.Contains("R1.1 [design] Rename it: FIX IT (you asked", r3.Body);
        Assert.Contains("Call it Baz.", r3.Body);
    }

    [Fact]
    public async Task Asking_about_everything_answered_in_time_settles_the_run()
    {
        using var env = new TestEnv(Script((1, [Out(Finding("design", "Rename it"))])));
        var r1 = await env.Start();
        Assert.Equal("verdicts_saved", env.Engine.Verdicts(r1.RunId!, [], [], ["R1.1"]).Status);
        Assert.Single(env.Notifications);
        Assert.Null(SubmitAnswer(env, r1.RunId!, "R1.1", UserDecision.Dismiss, "Leave it."));
        Assert.NotNull(SubmitAnswer(env, r1.RunId!, "R1.1", UserDecision.Fix)); // answered already

        var r2 = await env.Next(r1, Resp(Answer("R1.1", "ask")));
        Assert.Single(env.Notifications); // declared already, so no second notification
        Assert.Equal("decided", r2.Status);
        Assert.Equal(Outcome.Decided, State(env, r1).Finished!.Outcome);
        Assert.Contains("The author handed the last findings to the user, who decided them. Done.", Summary.Lines(State(env, r1)));
        Assert.Contains("R1.1 [design] Rename it: DON'T FIX", r2.Body);
        Assert.Contains("Leave it.", r2.Body);
    }

    [Fact]
    public async Task An_answer_is_printed_as_soon_as_the_user_sends_it()
    {
        using var env = new TestEnv(Script(
            (1, [Out(Finding("design", "Rename it"), Finding("bug", "Off by one"))]),
            (2, [Out()])));
        var r1 = await env.Start();
        env.Engine.Verdicts(r1.RunId!, ["R1.2"], [], ["R1.1"]);
        var buffer = new StringWriter();
        var o = TextWriter.Synchronized(buffer);
        string Printed() { lock (o) return buffer.ToString(); }
        var listening = env.Engine.AnswersAsync(r1.RunId!, o, CancellationToken.None);

        // Before the author's response: it's the author's turn, so it can apply the fix now.
        Assert.Null(SubmitAnswer(env, r1.RunId!, "R1.1", UserDecision.Fix, "Call it Baz."));
        for (var i = 0; i < 500 && !Printed().Contains("still answer it `ask`"); i++) await Task.Delay(20);
        Assert.Contains("### R1.1 [design] Rename it: FIX IT\nUser's comment: Call it Baz.", Printed());
        Assert.Contains("Apply it now", Printed());
        Assert.Empty(State(env, r1).Delivered); // only a head start: the next result still delivers it

        var r2 = await env.Next(r1, Resp(Answer("R1.1", "ask"), Answer("R1.2", "fix", "Fixed.")));
        Assert.Contains("R1.1 [design] Rename it: FIX IT", r2.Body);
        Assert.Equal(0, await listening.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("END: the run has ended.", Printed());
        Assert.Single(Printed().Split("### R1.1").Skip(1));
    }

    [Fact]
    public async Task Verdicts_refuse_to_fix_a_flagged_finding()
    {
        using var env = new TestEnv(Script((1, [Out(Flagged("Rename it"))])), instructions: "Ask me about renames.");
        var r1 = await env.Start();
        var v = env.Engine.Verdicts(r1.RunId!, ["R1.1"], []);
        Assert.Equal("invalid_verdicts", v.Status);
        Assert.Contains("flagged R1.1 askUser", v.Body);
        Assert.Empty(env.Notifications);
    }

    [Fact]
    public void Answers_file_keeps_the_first_answer_per_id()
    {
        var a = UserQuestions.Line(new UserAnswer { Id = "R1.1", Decision = UserDecision.Fix });
        var b = UserQuestions.Line(new UserAnswer { Id = "R1.1", Decision = UserDecision.Dismiss });
        var parsed = UserQuestions.ParseAnswers($"{a}\n{{torn\n{b}\n");
        Assert.Equal(UserDecision.Fix, Assert.Single(parsed).Value.Decision);
    }
}
