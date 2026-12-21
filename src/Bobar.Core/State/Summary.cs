using System.Globalization;
using Bobar.Core.Model;

namespace Bobar.Core.State;

/// <summary>§10: turns a run's state into the human-readable feed. Pure.</summary>
public static class Summary
{
    /// <param name="now">When given, in-progress lines carry a live elapsed time.</param>
    public static List<string> Lines(RunState s, DateTimeOffset? now = null)
    {
        var lines = new List<string>();
        var started = s.Started;
        var reviewerName = started is null ? "the reviewer" : $"{started.Reviewer} ({started.ReviewerConfig.ModelShort})";
        var finished = s.Finished is not null;

        for (var i = 0; i < s.Events.Count; i++)
        {
            var ev = s.Events[i];
            var isLast = i == s.Events.Count - 1;
            switch (ev)
            {
                case ReviewRequested { Lanes.Count: > 0 } e:
                {
                    var who = string.Join(", ", e.Lanes.Select(l => started!.LaneLabel(l)));
                    var text = e.Round == 1 ? $"Requesting reviews from {who}…" : $"Sending the author's response to {who} and requesting re-review…";
                    var round = s.Rounds.FirstOrDefault(r => r.Number == e.Round);
                    var pending = round?.Review is null && !finished;
                    lines.Add(Line(text, pending ? Live(e.T, now) : null));
                    break;
                }
                case ReviewRequested e:
                {
                    var text = s.IsExplore ? $"Asking {reviewerName} to explore the repository…"
                        : e.Round == 1 ? $"Requesting review from {(started is null ? "the reviewer" : reviewerName)}…"
                        : "Sending the author's response to the reviewer and requesting re-review…";
                    var round = s.Rounds.FirstOrDefault(r => r.Number == e.Round);
                    var pending = round?.Review is null && !finished;
                    lines.Add(Line(text, pending ? Live(e.T, now) : null));
                    break;
                }
                case ReviewerRetry { Fresh: true, Lane: { } lane } e:
                    lines.Add(Line($"{started!.LaneLabel(lane)}: the call in its resumed session failed ({Shorten(e.Reason)}); trying a fresh session…"));
                    break;
                case ReviewerRetry { Lane: { } lane } e:
                    lines.Add(Line($"{started!.LaneLabel(lane)}: call failed ({Shorten(e.Reason)}); retrying in {Duration(TimeSpan.FromSeconds(e.DelaySeconds))}…"));
                    break;
                case ReviewerRepair { Lane: { } lane } e:
                    lines.Add(Line($"{started!.LaneLabel(lane)}: output was invalid ({Shorten(e.Error)}); asking it to correct it…"));
                    break;
                case ReviewReceived { Lane: { } lane } e:
                    lines.Add(Line(ReviewText(e, started!.LaneLabel(lane)), $"{Duration(TimeSpan.FromMilliseconds(e.DurationMs))} · {Cost(e.CostUsd, started.ConfigOf(lane))}"));
                    break;
                case ReviewerDropped e:
                    lines.Add(Line($"{started!.LaneLabel(e.Lane)} dropped out in round {e.Round}: {Shorten(e.Reason)}"));
                    break;
                case ReviewerRetry { Fresh: true } e:
                    lines.Add(Line($"Reviewer call in the resumed session failed ({Shorten(e.Reason)}); trying a fresh session…"));
                    break;
                case ReviewerRetry e:
                    lines.Add(Line($"Reviewer call failed ({Shorten(e.Reason)}); retrying in {Duration(TimeSpan.FromSeconds(e.DelaySeconds))}…"));
                    break;
                case ReviewerRepair e:
                    lines.Add(Line($"Reviewer output was invalid ({Shorten(e.Error)}); asking it to correct it…"));
                    break;
                case ReviewReceived e:
                    lines.Add(Line(ReviewText(e, s.IsExplore ? "Explorer" : "Reviewer"), $"{Duration(TimeSpan.FromMilliseconds(e.DurationMs))} · {Cost(e.CostUsd, started)}"));
                    break;
                case AuthorResponded e when s.IsExplore:
                    lines.Add(Line($"Author accepted {(e.Fix.Total == 0 ? "none" : CountsText(e.Fix))}; rejected {(e.Rejected == 0 ? "none" : e.Rejected.ToString(CultureInfo.InvariantCulture))}."));
                    break;
                case AuthorResponded e:
                {
                    var fix = e.Fix.Total == 0 ? "none" : CountsText(e.Fix);
                    var rej = e.Rejected == 0 ? "none" : e.Rejected.ToString(CultureInfo.InvariantCulture);
                    var asks = e.Asked > 0 ? $"; asks you about {e.Asked}" : "";
                    var acting = isLast && !finished && now is not null; // live views only
                    lines.Add(Line($"Author will fix {fix}; rejects {rej}{asks}{(acting ? " (and is now acting on them…)" : ".")}"));
                    break;
                }
                case AwaitingDecisions e:
                {
                    var n = e.Ids.Count - e.Asked.Count;
                    var text = e.Reason switch
                    {
                        AwaitReason.Deadlock => $"{(s.IsMulti ? "Reviewers" : "Reviewer")} and author disagree on {Plural(n, "finding")}.",
                        AwaitReason.Questions => s.IsMulti ? "Nothing is left for the reviewers." : "Nothing is left for the reviewer.",
                        _ => n > 0 ? $"Round cap ({s.MaxRounds}) reached with {Plural(n, "rejected finding")}." : $"Round cap ({s.MaxRounds}) reached.",
                    };
                    if (e.Asked.Count > 0) text += $" {Plural(e.Asked.Count, "question")} still open.";
                    text += " Waiting for your decision…";
                    var pending = s.Decisions is null && !finished;
                    lines.Add(Line(text, pending ? Live(e.T, now) : null));
                    break;
                }
                case DecisionsSubmitted e:
                {
                    var parts = new List<string>();
                    if (e.Fix > 0) parts.Add($"fix {e.Fix}");
                    if (e.Dismiss > 0) parts.Add($"dismiss {e.Dismiss}");
                    lines.Add(Line($"You decided: {(parts.Count == 0 ? "nothing" : string.Join(", ", parts))}. Ending review session."));
                    break;
                }
                case AnswersDelivered e:
                {
                    var parts = new List<string>();
                    if (e.Fix.Count > 0) parts.Add($"fix {string.Join(", ", e.Fix)}");
                    if (e.Dismiss.Count > 0) parts.Add($"don't fix {string.Join(", ", e.Dismiss)}");
                    lines.Add(Line($"Passed your answers on to the author: {string.Join("; ", parts)}."));
                    break;
                }
                case DiscussRoundStarted e:
                {
                    var round = s.DiscussRounds.FirstOrDefault(r => r.Number == e.Round);
                    var pending = !finished && round is not null && round.Live.Any(sh => !round.Replies.ContainsKey(sh) && round.Dropped.All(d => d.Discusser != sh));
                    lines.Add(Line($"Round {e.Round} of {s.MaxRounds}: {string.Join(", ", e.Live)} {(e.Round == 1 ? "answering" : "revising")}…", pending ? Live(e.T, now) : null));
                    break;
                }
                case DiscusserRetry { Fresh: true } e:
                    lines.Add(Line($"{e.Discusser}: the call in its resumed session failed ({Shorten(e.Reason)}); trying a fresh session…"));
                    break;
                case DiscusserRetry e:
                    lines.Add(Line($"{e.Discusser}: call failed ({Shorten(e.Reason)}); retrying in {Duration(TimeSpan.FromSeconds(e.DelaySeconds))}…"));
                    break;
                case DiscusserRepair e:
                    lines.Add(Line($"{e.Discusser}: output was invalid ({Shorten(e.Error)}); asking it to correct it…"));
                    break;
                case DiscusserReplied e:
                {
                    var what = e.Round == 1 ? "wrote its solution" : "revised its solution";
                    var msgs = e.MessagesTo.Count == 0 ? "" : $" ({Plural(e.MessagesTo.Count, "message")}: {string.Join(", ", e.MessagesTo)})";
                    var cfg = started?.Discussers.FirstOrDefault(d => d.Shorthand == e.Discusser)?.Config;
                    lines.Add(Line($"{e.Discusser} {what}{msgs}.", $"{Duration(TimeSpan.FromMilliseconds(e.DurationMs))} · {Cost(e.CostUsd, cfg)}"));
                    break;
                }
                case DiscusserDropped e:
                    lines.Add(Line($"{e.Discusser} dropped out in round {e.Round}: {Shorten(e.Reason)}"));
                    break;
                case DiscussionEnded e:
                {
                    var pending = !finished && s.Questions is null;
                    lines.Add(Line(e.Early
                        ? $"Discussion ended early, after round {e.Round}: fewer than two participants left. Waiting for the author's report…"
                        : $"Discussion ended after round {e.Round}. Waiting for the author's report…", pending ? Live(e.T, now) : null));
                    break;
                }
                case QuestionsAsked e:
                {
                    var pending = !finished && s.Answers is null;
                    lines.Add(Line($"The author asked you {Plural(e.Count, "question")}. Waiting for your answers…", pending ? Live(e.T, now) : null));
                    break;
                }
                case AnswersSubmitted e:
                {
                    var pending = !finished;
                    lines.Add(Line($"You answered {Plural(e.Count, "question")}. Waiting for the author's report…", pending ? Live(e.T, now) : null));
                    break;
                }
                case RunFinished e:
                    switch (e.Outcome)
                    {
                        case Outcome.Reported: lines.Add(Line("The author sent its report. Done.")); break;
                        case Outcome.Explored: lines.Add(Line($"{Capitalize(e.Message)}. Done.")); break;
                        case Outcome.Clean when s.IsExplore: lines.Add(Line("Nothing to report. Done.")); break;
                        case Outcome.Clean when s.IsMulti: lines.Add(Line("Every reviewer came back clean. Done.")); break;
                        case Outcome.Clean: lines.Add(Line("The review is clean. Done.")); break;
                        case Outcome.Cap: lines.Add(Line($"Round cap ({s.MaxRounds}) reached; the author's last fixes were not re-reviewed. Done.")); break;
                        // A run settled by the user's answers during the loop; one decided at the end has its decisions line.
                        case Outcome.Decided when s.Decisions is null: lines.Add(Line($"{Capitalize(e.Message)}. Done.")); break;
                        case Outcome.Cancelled: lines.Add(Line(string.IsNullOrWhiteSpace(e.Message) ? "Cancelled." : $"Cancelled: {e.Message}")); break;
                        case Outcome.Error: lines.Add(Line($"Error: {e.Message}")); break;
                    }
                    break;
            }
        }
        return lines;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public static string ReviewText(ReviewReceived e, string who = "Reviewer")
    {
        var n = e.Findings.Count > 0 ? e.Findings.Count : e.Counts.Total;
        var withdrew = e.Withdrawn > 0 ? $"; withdrew {e.Withdrawn}" : "";
        if (n == 0) return $"{who} returned no findings{withdrew}.";
        string detail;
        if (e.Round == 1 || e.Findings.Count == 0)
        {
            detail = CountsText(e.Counts);
        }
        else
        {
            detail = string.Join(", ", e.Findings
                .GroupBy(f => (f.Severity, f.Origin))
                .OrderBy(g => g.Key.Severity).ThenBy(g => OriginOrder(g.Key.Origin))
                .Select(g => $"{g.Count()} {g.Key.Severity.Name()} ({g.Key.Origin.Name()})"));
        }
        return $"{who} returned {Plural(n, "finding")}: {detail}{withdrew}.";
    }

    public static string CountsText(SeverityCounts c)
        => string.Join(", ", Enum.GetValues<Severity>().Where(s => c[s] > 0).Select(s => $"{c[s]} {s.Name()}"));

    private static int OriginOrder(FindingOrigin o) => o switch { FindingOrigin.Maintained => 0, FindingOrigin.Repeated => 1, _ => 2 };

    public static string Plural(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var m = (int)t.TotalMinutes;
        return $"{m}m{t.Seconds:00}s";
    }

    public static string Cost(double? usd, RunStarted? started) => Cost(usd, started?.ReviewerConfig);

    public static string Cost(double? usd, ReviewerConfig? reviewer)
    {
        if (reviewer?.Kind == ReviewerKinds.Claude) return "subscription";
        if (usd is null) return "cost unknown";
        return "$" + usd.Value.ToString(usd.Value >= 1 ? "0.00" : "0.000", CultureInfo.InvariantCulture);
    }

    /// <summary>A feed line: text, plus a right-hand detail (time, cost).</summary>
    private static string Line(string text, string? detail = null) => detail is null ? text : $"{text}   {detail}";

    private static string? Live(DateTimeOffset since, DateTimeOffset? now) => now is null ? null : Duration(now.Value - since);

    public static string Ago(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalSeconds < 60) return $"{(int)t.TotalSeconds}s";
        if (t.TotalMinutes < 60) return $"{(int)t.TotalMinutes}m";
        if (t.TotalHours < 48) return $"{(int)t.TotalHours}h";
        return $"{(int)t.TotalDays}d";
    }

    private static string Shorten(string s)
    {
        s = s.ReplaceLineEndings(" ").Trim();
        return s.Length <= 160 ? s : s[..157] + "…";
    }
}
