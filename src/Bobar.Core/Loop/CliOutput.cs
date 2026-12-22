using System.Text;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.State;
using static Bobar.Core.Loop.CommandResult;

namespace Bobar.Core.Loop;

/// <summary>Renders the Markdown results Claude reads (§8).</summary>
public static partial class CliOutput
{
    public const string Cli = "bobar-cli";

    public static CommandResult Findings(RunState s, ReviewFile review)
    {
        if (s.IsExplore) return ExploreFindings(s, review);
        var sb = new StringBuilder();
        var counts = SeverityCounts.Of(review.Findings.Select(f => f.Severity));
        if (s.IsMulti) AppendLaneFindings(sb, s, review, counts);
        else
        {
            sb.Append($"## Round {review.Round}: the reviewer returned {Summary.Plural(review.Findings.Count, "finding")} ({Summary.CountsText(counts)})");
            if (review.Withdrawn.Count > 0) sb.Append($"; withdrew {review.Withdrawn.Count} ({string.Join(", ", review.Withdrawn)})");
            sb.Append("\n\n");
            foreach (var f in review.Findings) Rendering.AppendFinding(sb, f, "###");
        }
        sb.Append("---\n\n");
        sb.Append("For each finding, decide honestly: fix real problems; reject noise, misreadings and taste disagreements with a concrete reason (cite path:line). ");
        sb.Append("Answer `ask` to hand a finding to the user instead: required for a finding marked askUser (unless you reject it as wrong; it can't be `fix`), and allowed for any other when you are honestly unsure and the call turns on the user's preferences. Don't use it to pass off work. In its reasoning, say what the user is deciding and your view. The user answers in BobarCode while the loop goes on; their answers reach you at the top of a later result. ");
        sb.Append($"Before applying any fix, declare the verdicts you haven't declared yet, so the user sees them (foreground, returns at once): `{Cli} review verdicts {s.RunId} --fix <ids> --reject <ids> --ask <ids>` (comma-separated ids; omit an empty option). ");
        sb.Append("Apply the fixes (no full test suite or typecheck between rounds; at most a quick targeted check for a non-trivial fix: the full run comes once at the end, if you changed code), then send your response, answering every id exactly once:\n\n");
        sb.Append(NextCommand(s.RunId, review.Findings.Select(f => f.Id)));
        sb.Append($"\nThis was review round {review.Round} of at most {s.MaxRounds}. Don't commit during the loop.\n");
        return new(Statuses.Findings, s.RunId, review.Round, sb.ToString());
    }

    /// <summary>A parallel review's round: one section per lane called this round, each reviewer's findings under it.</summary>
    private static void AppendLaneFindings(StringBuilder sb, RunState s, ReviewFile review, SeverityCounts counts)
    {
        var round = s.Rounds.First(r => r.Number == review.Round);
        sb.Append($"## Round {review.Round}: {Summary.Plural(round.Lanes.Count, "reviewer")} returned {Summary.Plural(review.Findings.Count, "finding")} ({Summary.CountsText(counts)})\n\n");
        sb.Append("The reviewers work in parallel and independently: none sees another's findings. When two report the same problem, fix it once and answer both (e.g. \"same as R1b.2\").\n\n");
        foreach (var lane in round.Lanes)
        {
            var mine = review.Findings.Where(f => LaneIds.Of(f.Id) == lane).ToList();
            var withdrawn = review.Withdrawn.Where(id => LaneIds.Of(id) == lane).ToList();
            var label = $"Reviewer {s.Started!.LaneLabel(lane)} ({s.Started.ConfigOf(lane).ModelWithEffort})";
            if (round.Dropped.FirstOrDefault(d => d.Lane == lane) is { } dropped) { sb.Append($"### {label}: dropped out ({dropped.Reason})\n\n"); continue; }
            sb.Append($"### {label}: {(mine.Count == 0 ? "no findings, so it is done" : Summary.Plural(mine.Count, "finding"))}");
            if (withdrawn.Count > 0) sb.Append($"; withdrew {string.Join(", ", withdrawn)}");
            sb.Append("\n\n");
            foreach (var f in mine) Rendering.AppendFinding(sb, f, "####");
        }
    }

    private static CommandResult ExploreFindings(RunState s, ReviewFile review)
    {
        var sb = new StringBuilder();
        var counts = SeverityCounts.Of(review.Findings.Select(f => f.Severity));
        sb.Append($"## The explorer returned {Summary.Plural(review.Findings.Count, "finding")} ({Summary.CountsText(counts)})\n\n");
        foreach (var f in review.Findings) Rendering.AppendFinding(sb, f, "###");
        sb.Append("---\n\n");
        sb.Append("For each finding, decide honestly whether to accept it (`fix`: you will implement it) or reject it, with a concrete reason; for a reject, one sentence naming the path or symbol (later explorations see it). ");
        sb.Append($"To show your verdicts in BobarCode while you decide: `{Cli} review verdicts {s.RunId} --fix <ids> --reject <ids>` (display only). ");
        sb.Append("Edit nothing until this command returns `done`:\n\n");
        sb.Append(FinishCommand(s.RunId, review.Findings.Select(f => f.Id)));
        return new(Statuses.Findings, s.RunId, review.Round, sb.ToString());
    }

    public static string FinishCommand(string runId, IEnumerable<string> ids)
        => ResponseCommand($"explore finish {runId}", ids, "]}", "fix|reject");

    public static CommandResult InvalidExploreResponse(RunState s, IEnumerable<string> ids, string errors)
        => new(Statuses.InvalidResponse, s.RunId, 1,
            $"The answer was not accepted (the exploration is still waiting for it):\n{errors}\n\nFix the JSON and run `explore finish` again:\n\n{FinishCommand(s.RunId, ids)}", 2);

    public static string NextCommand(string runId, IEnumerable<string> ids) => ResponseCommand($"review next {runId}", ids, "]}", "fix|reject|ask");

    /// <summary>A heredoc'd response command with one row per id (<paramref name="actions"/> lists the choices); <paramref name="close"/> ends the JSON.</summary>
    private static string ResponseCommand(string command, IEnumerable<string> ids, string close, string actions)
    {
        var sb = new StringBuilder();
        sb.Append($"```\n{Cli} {command} --response - <<'EOF'\n{{\"responses\": [\n");
        var list = ids.ToList();
        for (var i = 0; i < list.Count; i++)
            sb.Append($"  {{\"id\": \"{list[i]}\", \"action\": \"{actions}\", \"reasoning\": \"...\"}}{(i < list.Count - 1 ? "," : "")}\n");
        sb.Append(close).Append("\nEOF\n```\n");
        return sb.ToString();
    }

    public static CommandResult InvalidResponse(RunState s, int round, IEnumerable<string> ids, string errors)
        => new(Statuses.InvalidResponse, s.RunId, round,
            $"The response was not accepted (no round was consumed):\n{errors}\n\nFix the JSON and run `next` again:\n\n{NextCommand(s.RunId, ids)}", 2);

    public static CommandResult Awaiting(RunState s, bool decisionsWritten)
    {
        var a = s.Awaiting!;
        var rejected = a.Ids.Except(a.Asked).ToList();
        var why = a.Reason switch
        {
            AwaitReason.Deadlock => $"The reviewer maintained {Summary.Plural(rejected.Count, "finding")} you rejected ({string.Join(", ", rejected)}), so the loop is deadlocked.",
            AwaitReason.Questions => "Nothing is left for the reviewer: it found nothing more, or you handed the remaining findings to the user.",
            _ => rejected.Count > 0
                ? $"The round cap ({s.MaxRounds}) was reached with {Summary.Plural(rejected.Count, "rejected finding")} ({string.Join(", ", rejected)})."
                : $"The round cap ({s.MaxRounds}) was reached.",
        };
        if (a.Asked.Count > 0) why += $" The user hasn't answered {Summary.Plural(a.Asked.Count, "question")} yet ({string.Join(", ", a.Asked)}); they decide {(a.Asked.Count == 1 ? "it" : "them")} now, with the rest.";
        var body = decisionsWritten
            ? $"{why}\n\nThe user has submitted their decisions. Run `{Cli} review wait {s.RunId}` to collect them."
            : $"{why}\n\nThe user is deciding in BobarCode. Run `{Cli} review wait {s.RunId}` in the background (don't poll; you'll be notified when it returns), then act on the decisions it prints.";
        return new(Statuses.AwaitingDecisions, s.RunId, a.Round, body);
    }

    public static CommandResult Decided(RunState s, IReadOnlyList<RoundData> rounds, DecisionsFile d)
    {
        var sb = new StringBuilder();
        var round = s.Awaiting?.Round ?? s.CurrentRound?.Number ?? 0;
        var asked = s.Awaiting?.Asked ?? [];
        sb.Append("## The user's decisions\n\n");
        foreach (var item in d.Decisions)
        {
            var f = rounds.Select(r => r.Review?.Findings.FirstOrDefault(x => x.Id == item.Id)).LastOrDefault(x => x is not null);
            var verdict = asked.Contains(item.Id)
                ? item.Decision == UserDecision.Fix ? "FIX IT (you asked; the user wants it fixed)" : "DON'T FIX (you asked; the user doesn't want it fixed)"
                : item.Decision == UserDecision.Fix ? "FIX IT (the user sides with the reviewer)" : "DISMISS (the user sides with you)";
            sb.Append($"### {item.Id} {(f is null ? "" : $"[{f.Severity.Name()}] {f.Title}")}: {verdict}\n");
            if (!string.IsNullOrWhiteSpace(item.Comment)) sb.Append($"User's comment: {item.Comment.Trim()}\n");
            if (f is not null)
            {
                if (f.Refs.Count > 0) sb.Append(string.Join(", ", f.Refs)).Append('\n');
                if (item.Decision == UserDecision.Fix) sb.Append(f.Explanation.Trim()).Append('\n');
            }
            sb.Append('\n');
        }
        if (!string.IsNullOrWhiteSpace(d.Comment)) sb.Append($"Overall comment from the user: {d.Comment.Trim()}\n\n");
        var fixes = d.Decisions.Count(x => x.Decision == UserDecision.Fix);
        var then = s.Hindsight is null ? "Then send your hindsight (below), then report" : "Then report";
        sb.Append(fixes > 0
            ? $"Apply the findings marked FIX IT (and follow the comments). {FinalCheck}{then} to the user. The review run has ended: don't call `next`.\n"
            : $"Nothing to fix (follow any comments). {FinalCheck}{then} to the user. The review run has ended.\n");
        AppendHindsight(sb, s);
        return new(Statuses.Decided, s.RunId, round, sb.ToString());
    }

    /// <summary>The user's answers to findings the author asked about, given during the loop, for the top of a result.</summary>
    /// <param name="inLoop">More rounds follow, so the fix answers are applied now and re-reviewed with the round's fixes.</param>
    public static string UserAnswers(IReadOnlyList<(StoredFinding Finding, UserAnswer Answer)> list, bool inLoop)
    {
        var sb = new StringBuilder("## The user answered your questions\n\n");
        foreach (var (f, a) in list) sb.Append(AnswerBlock(f, a)).Append('\n');
        sb.Append("(If `review answers` already showed you some of these and you applied them, don't apply them again.)\n\n");
        sb.Append(inLoop
            ? "Apply the FIX IT answers now, along with this round's fixes (the next review checks them), and follow the comments. They aren't part of your response: answer only this round's ids.\n\n---\n\n"
            : "Apply the FIX IT answers (and follow the comments) along with whatever follows below.\n\n---\n\n");
        return sb.ToString();
    }

    /// <summary>One answer as `review answers` prints it, the moment the user sends it.</summary>
    public static string LiveAnswer(StoredFinding f, UserAnswer a)
        => AnswerBlock(f, a)
           + (a.Decision != UserDecision.Fix ? "Leave it as it is (and follow any comment)." : "Apply it now, even while a review is running (and follow any comment).")
           + $" If you haven't sent the response that covers {f.Id} yet, still answer it `ask` there.\n";

    private static string AnswerBlock(StoredFinding f, UserAnswer a)
    {
        var sb = new StringBuilder($"### {f.Id} [{f.Severity.Name()}] {f.Title}: {(a.Decision == UserDecision.Fix ? "FIX IT" : "DON'T FIX")}\n");
        if (!string.IsNullOrWhiteSpace(a.Comment)) sb.Append($"User's comment: {a.Comment.Trim()}\n");
        if (a.Decision == UserDecision.Fix)
        {
            if (f.Refs.Count > 0) sb.Append(string.Join(", ", f.Refs)).Append('\n');
            sb.Append(f.Explanation.Trim()).Append('\n');
        }
        return sb.ToString();
    }

    public static CommandResult Finished(RunState s, string? extra = null)
    {
        var f = s.Finished!;
        var round = s.CurrentRound?.Number;
        var feed = Feed(s);
        if (s.IsExplore) return ExploreFinished(s, extra, feed);
        if (s.IsDiscuss) return DiscussFinished(s, extra, feed);
        var (status, title, exit) = f.Outcome switch
        {
            Outcome.Clean => (Statuses.Done, $"## Review finished: clean (round {round})", 0),
            Outcome.Cap => (Statuses.Done, $"## Review finished: round cap ({s.MaxRounds}) reached; the last fixes were not re-reviewed", 0),
            Outcome.Decided => (Statuses.Decided, "## Review finished: the user decided", 0),
            Outcome.Cancelled => (Statuses.Cancelled, "## Review cancelled\n\nThis was deliberate (the reason is in the last line below), not a failure: don't retry or restart the run.", 0),
            _ => (Statuses.Error, $"## Review ended with an error\n\n{f.Message}", 1),
        };
        var sb = new StringBuilder($"{title}\n\n{(extra is null ? "" : extra + "\n\n")}```\n{feed}\n```\n\n");
        sb.Append(FinalCheck);
        sb.Append(s.WantsHindsight && s.Hindsight is null ? "Then send your hindsight (below), then report to the user.\n" : "\n");
        AppendHindsight(sb, s);
        sb.Append("\n" + ReportLine(s));
        return new(status, s.RunId, round, sb.ToString(), exit);
    }

    private static CommandResult ExploreFinished(RunState s, string? extra, string feed)
    {
        var f = s.Finished!;
        var (status, title, exit) = f.Outcome switch
        {
            Outcome.Explored => (Statuses.Done, $"## Exploration finished: {f.Message}", 0),
            Outcome.Clean => (Statuses.Done, "## Exploration finished: no findings", 0),
            Outcome.Cancelled => (Statuses.Cancelled, "## Exploration cancelled\n\nThis was deliberate (the reason is in the last line below), not a failure: don't retry or restart the run.", 0),
            _ => (Statuses.Error, $"## Exploration ended with an error\n\n{f.Message}", 1),
        };
        var sb = new StringBuilder($"{title}\n\n{(extra is null ? "" : extra + "\n\n")}```\n{feed}\n```\n");
        if (s.WantsHindsight && s.Hindsight is null)
            sb.Append("\nSend your hindsight on this exploration once you know how its findings held up (after the change you chose, if any, has been reviewed); it rates the explorer.\n\n").Append(HindsightRequest(s));
        else AppendHindsight(sb, s);
        return new(status, s.RunId, 1, sb.ToString(), exit);
    }

    /// <summary>The once-per-run full check that replaces per-round test runs (skill step 4).</summary>
    private const string FinalCheck = "If you changed code in this run (round fixes, fixes the user ordered at the end, or fixes before a cancel; not just a plan file), run the project's full tests and typecheck once now and fix anything they catch. ";

    private static string ReportLine(RunState s)
        => "Report to the user in a few lines: rounds, what you fixed, what you rejected and why, and how it ended"
           + (s.WantsHindsight ? "; also your usefulness rating and the findings your hindsight lists as accepted or rejected wrongly (nothing is reverted)." : ".");

    /// <summary>The hindsight request (or a note that it's in), for a finished run that wants one.</summary>
    private static void AppendHindsight(StringBuilder sb, RunState s)
    {
        if (!s.WantsHindsight) return;
        if (s.Hindsight is { } h)
        {
            var lanes = h.Lanes is { Count: > 0 } hl ? "; " + string.Join(", ", hl.Select(x => $"{x.Key}: {Hindsight.Rating(x.Value.Usefulness)}")) : "";
            sb.Append($"\nYour hindsight is in ({Hindsight.Rating(h.Usefulness)}{lanes}). Sending it again (`{Cli} review hindsight {s.RunId} --input -`) replaces it.\n");
            return;
        }
        sb.Append('\n').Append(HindsightRequest(s));
    }

    public static string HindsightRequest(RunState s)
    {
        var runId = s.RunId;
        var lanes = s.IsMulti ? ReviewEngine.RatedLanes(s) : [];
        var sb = new StringBuilder();
        sb.Append("## Hindsight\n\n");
        sb.Append("The run is over. Look back on it as a whole and say, candidly, how useful it was, which of your calls you would now make differently, and what BobarCode should change. This is for improving BobarCode: nothing is re-reviewed or reverted.\n\n");
        sb.Append($"- `usefulness`: {Hindsight.Min}–{Hindsight.Max} for the whole run. Count how many significant or severe issues it caught, not just the worst one. Wrong findings and churn pull it down; cost doesn't count.\n");
        for (var i = 0; i < Hindsight.Anchors.Count; i++) sb.Append($"  - {i + 1}: {Hindsight.Anchors[i]}\n");
        sb.Append($"  - Severe: {Hindsight.Severe}. Significant: {Hindsight.Significant}.\n");
        sb.Append("- `acceptedWrongly`: findings you answered `fix` but in hindsight shouldn't have (needless, wrong, or churn), each with why.\n");
        sb.Append("- `rejectedWrongly`: findings you answered `reject` that in hindsight were right, each with why. Include ones the reviewer then withdrew, and ones the user sided with you on.\n");
        sb.Append("- `notes`: Markdown. Why this rating, and what (if anything) should change in BobarCode to make it more useful, e.g. the reviewer's prompt, the round cap, how severities are handled, friction in the loop. Write \"Nothing to change.\" if nothing.\n");
        if (lanes.Count > 0)
        {
            sb.Append("- `reviewers`: this run had several reviewers in parallel, and BobarCode compares them by these ratings. Rate each one below on the same scale, **as if it had been the only reviewer**: credit it for every issue it caught, even one another reviewer caught too. Its `reason` is a sentence or two.\n");
            foreach (var l in lanes) sb.Append($"  - `{l}`: {s.Started!.LaneLabel(l)} ({s.Started.ConfigOf(l).ModelWithEffort}); its findings are the `R<k>{l}.<n>` ids\n");
            sb.Append("  `usefulness` then rates the run as a whole.\n");
        }
        sb.Append($"\nSend it (it returns at once; no need to run it in the background):\n\n");
        sb.Append(HindsightCommand(runId, lanes));
        return sb.ToString();
    }

    public static string HindsightCommand(string runId, IReadOnlyList<string>? lanes = null)
    {
        var reviewers = lanes is { Count: > 0 }
            ? ",\n \"reviewers\": [" + string.Join(",\n   ", lanes.Select(l => $"{{\"lane\": \"{l}\", \"usefulness\": <1-10>, \"reason\": \"...\"}}")) + "]"
            : "";
        return $"```\n{Cli} review hindsight {runId} --input - <<'EOF'\n{{\"usefulness\": <1-10>,\n \"acceptedWrongly\": [{{\"id\": \"...\", \"why\": \"...\"}}],\n \"rejectedWrongly\": [{{\"id\": \"...\", \"why\": \"...\"}}],\n \"notes\": \"...\"{reviewers}}}\nEOF\n```\nUse `[]` for a list with nothing in it.\n";
    }

    public static CommandResult HindsightSaved(RunState s, HindsightFile h)
    {
        var sb = new StringBuilder();
        sb.Append($"Hindsight saved: {Hindsight.Rating(h.Usefulness)} ({Hindsight.Anchor(h.Usefulness)}); {h.AcceptedWrongly.Count} accepted wrongly, {h.RejectedWrongly.Count} rejected wrongly.\n");
        if (h.Reviewers is { Count: > 0 } rs) sb.Append("Per reviewer: ").Append(string.Join(", ", rs.Select(x => $"{s.Started?.LaneLabel(x.Lane)} {Hindsight.Rating(x.Usefulness)}"))).Append(".\n");
        sb.Append('\n');
        if (!s.IsExplore) sb.Append(ReportLine(s)).Append('\n');
        return new(Statuses.HindsightSaved, s.RunId, null, sb.ToString());
    }

    public static CommandResult InvalidHindsight(RunState s, string errors)
        => new(Statuses.InvalidHindsight, s.RunId, null,
            $"The hindsight was not accepted:\n{errors}\n\nFix the JSON and run it again:\n\n{(s.IsDiscuss ? DiscussHindsightCommand(s.RunId) : HindsightCommand(s.RunId, s.IsMulti ? ReviewEngine.RatedLanes(s) : null))}", 2);

    public static CommandResult Running(RunState s, bool liveHolder)
    {
        var k = s.IsDiscuss ? s.CurrentDiscussRound?.Number : s.CurrentRound?.Number;
        var feed = Feed(s, DateTimeOffset.Now);
        var note = liveHolder
            ? "A bobar-cli process is working on it."
            : $"No bobar-cli process is working on it: the process was probably killed. `{Cli} review cancel {s.RunId}` ends the run.";
        var what = s.IsDiscuss ? $"The discussion is on round {k ?? 1} of {s.MaxRounds}." : $"The reviewer is on round {k ?? 1}.";
        return new(Statuses.Running, s.RunId, k, $"{what} {note}\n\n```\n{feed}\n```\n");
    }

    public static CommandResult Busy(RunPaths run, int? pid)
        => new(Statuses.Busy, run.RunId, null,
            $"Another bobar-cli process{(pid is null ? "" : $" (pid {pid})")} is working on this run right now. Wait for it to finish, or `{Cli} review cancel {run.RunId}`.", 1);
}
