using System.Globalization;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;

namespace Bobar.Core.State;

/// <summary>The author's look back on a finished run: the rating scale and its wording.</summary>
public static class Hindsight
{
    public const int Min = 1;
    public const int Max = 10;

    /// <summary>The anchor for each rating; index 0 is rating 1. Counts matter as well as severity.</summary>
    public static readonly IReadOnlyList<string> Anchors =
    [
        "Net harm: wasted time or pushed me into worse code",
        "Nothing useful, only noise",
        "Only nits",
        "One or two minor improvements",
        "Several minor improvements",
        "Made useful suggestions",
        "Caught a significant issue",
        "Caught several significant issues",
        "Caught a severe issue",
        "Caught several severe issues, or a severe one plus significant ones",
    ];

    public const string Severe = "wrong results, data loss, a security hole, or a crash on a main path";
    public const string Significant = "a real bug or design flaw worth fixing before merge";

    public static string Anchor(int usefulness) => usefulness is >= Min and <= Max ? Anchors[usefulness - 1] : "";

    public static string Rating(int usefulness) => $"{usefulness}/{Max}";
}

/// <summary>
/// A finding the author regrets its call on. Severity, title, explanation and refs come from review.json,
/// AuthorAction ("fix"/"reject") and AuthorReasoning from response.json, UserDecision from decisions.json; empty/null when not found.
/// </summary>
public sealed record HindsightRow(string Id, Severity? Severity, string Title, string Why,
    string Explanation = "", string Refs = "", string AuthorAction = "", string AuthorReasoning = "", string UserDecision = "");

/// <summary>A hindsight as the GUI shows it. Pure. ShouldChange: a discussion hindsight's "what BobarCode should change",
/// kept apart from Notes (its reason) so each is rendered as Markdown on its own and the label between them stays plain.</summary>
public sealed record HindsightView(int Usefulness, string Anchor, IReadOnlyList<HindsightRow> AcceptedWrongly, IReadOnlyList<HindsightRow> RejectedWrongly, string Notes, string ShouldChange = "",
    IReadOnlyList<LaneRating>? Reviewers = null)
{
    /// <param name="started">For a parallel review's per-reviewer ratings: the lanes' labels.</param>
    public static HindsightView Build(HindsightFile h, IReadOnlyList<RoundData> rounds, DecisionsFile? decisions = null, RunStarted? started = null)
    {
        var byId = rounds.Where(r => r.Review is not null).SelectMany(r => r.Review!.Findings).ToDictionary(f => f.Id);
        var answers = rounds.Where(r => r.Response is not null).SelectMany(r => r.Response!.Responses).ToDictionary(x => x.Id);
        HindsightRow Row(HindsightItem i)
        {
            var answered = answers.TryGetValue(i.Id, out var a);
            var action = !answered ? "" : a!.Action.Name();
            var reasoning = answered ? a!.Reasoning?.Trim() ?? "" : "";
            var dec = SummaryTable.DecisionText(decisions, i.Id);
            return byId.TryGetValue(i.Id, out var f)
                ? new HindsightRow(i.Id, f.Severity, f.Title, i.Why, f.Explanation, string.Join(", ", f.Refs), action, reasoning, dec)
                : new HindsightRow(i.Id, null, "", i.Why, AuthorAction: action, AuthorReasoning: reasoning, UserDecision: dec);
        }
        List<HindsightRow> Rows(List<HindsightItem> items) => items.Select(Row).ToList();
        var reviewers = h.Reviewers?.Select(x => new LaneRating(started?.LaneLabel(x.Lane) ?? x.Lane, started?.ConfigOf(x.Lane).ModelWithEffort ?? "",
            Hindsight.Rating(x.Usefulness), Hindsight.Anchor(x.Usefulness), x.Reason)).ToList();
        return new(h.Usefulness, Hindsight.Anchor(h.Usefulness), Rows(h.AcceptedWrongly), Rows(h.RejectedWrongly), h.Notes, Reviewers: reviewers);
    }
}

/// <summary>A parallel review's rating of one of its reviewers, as if it had been the only one.</summary>
public sealed record LaneRating(string Reviewer, string Model, string Rating, string Anchor, string Reason);

/// <summary>One reviewer (shorthand + model) across all its finished runs.</summary>
public sealed record ReviewerStatsRow(
    string Reviewer,
    string Model,
    int Runs,
    int Rated,
    double? Usefulness,
    string CostPerRun,
    string TimePerRun,
    string AcceptedWrongly,
    string RejectedWrongly)
{
    public string UsefulnessText => Usefulness is { } u ? u.ToString("0.0", CultureInfo.InvariantCulture) : "–";
    /// <summary>What the user's own rating of this row is stored under (gui.json).</summary>
    public string Key => $"{Reviewer}|{Model}";
}

/// <summary>The Reviewers window: how useful each reviewer has been, next to what it cost. Pure.</summary>
public static class ReviewerStats
{
    /// <summary>One reviewer's part in one finished run: the run itself, or one lane of a parallel review.</summary>
    /// <param name="Complete">Its time and cost are known in full (not an error run, not a lane that dropped out).</param>
    private sealed record Sample(string Reviewer, ReviewerConfig Config, bool Explore, int? Usefulness, int AcceptedWrongly, int RejectedWrongly,
        int Fixes, int Rejects, bool Complete, double DurationMs, double? Cost);

    /// <summary>Finished runs only, cancelled ones excluded. Rates count only runs with a hindsight. Each lane of a parallel review counts
    /// as a run of its reviewer, rated by the author's rating of that reviewer.</summary>
    public static List<ReviewerStatsRow> Build(IEnumerable<RunState> runs)
    {
        return runs
            // A discussion's score rates the discussion, not a reviewer.
            .Where(s => s.Started is not null && s.WantsHindsight && !s.IsDiscuss)
            .SelectMany(Samples)
            // An exploration (one call over the whole repo) and a review loop cost and take very different amounts.
            .GroupBy(x => (x.Reviewer, x.Config.Kind, x.Config.Provider, x.Config.Model, x.Explore))
            .Select(g => Row(g.Key.Reviewer + (g.Key.Explore ? " (explore)" : ""), string.IsNullOrEmpty(g.Key.Provider) ? g.Key.Model : $"{g.Key.Provider}/{g.Key.Model}", g.ToList()))
            .OrderByDescending(r => r.Runs).ThenBy(r => r.Reviewer, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Model, StringComparer.Ordinal)
            .ToList();
    }

    private static IEnumerable<Sample> Samples(RunState s)
    {
        var st = s.Started!;
        var error = s.Finished!.Outcome == Outcome.Error;
        if (!s.IsMulti)
        {
            var reviews = s.Rounds.Select(r => r.Review).OfType<ReviewReceived>().ToList();
            var h = s.Hindsight;
            yield return new Sample(st.Reviewer, st.ReviewerConfig, s.IsExplore, h?.Usefulness, h?.AcceptedWrongly ?? 0, h?.RejectedWrongly ?? 0,
                s.Rounds.Sum(r => r.Response?.Fix.Total ?? 0), s.Rounds.Sum(r => r.Response?.Rejected ?? 0),
                !error, reviews.Sum(r => (double)r.DurationMs), reviews.Any(r => r.CostUsd is null) ? null : reviews.Sum(r => r.CostUsd!.Value));
            yield break;
        }
        foreach (var lane in st.Lanes!)
        {
            var reviews = s.Rounds.Select(r => r.Reviews.GetValueOrDefault(lane.Id)).OfType<ReviewReceived>().ToList();
            if (reviews.Count == 0) continue;
            var score = s.Hindsight?.Lanes?.GetValueOrDefault(lane.Id);
            var dropped = s.Rounds.Any(r => r.Dropped.Any(d => d.Lane == lane.Id));
            yield return new Sample(lane.Shorthand, lane.Config, false, score?.Usefulness, score?.AcceptedWrongly ?? 0, score?.RejectedWrongly ?? 0,
                s.Rounds.Sum(r => r.Response?.Lanes?.GetValueOrDefault(lane.Id)?.Fix ?? 0), s.Rounds.Sum(r => r.Response?.Lanes?.GetValueOrDefault(lane.Id)?.Rejected ?? 0),
                !error && !dropped, reviews.Sum(r => (double)r.DurationMs), reviews.Any(r => r.CostUsd is null) ? null : reviews.Sum(r => r.CostUsd!.Value));
        }
    }

    private static ReviewerStatsRow Row(string reviewer, string model, List<Sample> runs)
    {
        var config = runs[0].Config;
        var rated = runs.Where(x => x.Usefulness is not null).ToList();
        double? usefulness = rated.Count > 0 ? rated.Average(x => x.Usefulness!.Value) : null;

        // Error runs lose the time and cost of the failed call (it isn't in any event), so they'd look cheap and fast.
        var complete = runs.Where(x => x.Complete).ToList();
        string cost, time;
        if (config.Kind == ReviewerKinds.Claude) cost = "subscription";
        else
        {
            var known = complete.Select(x => x.Cost).OfType<double>().ToList();
            cost = known.Count == 0 ? "cost unknown" : Summary.Cost(known.Average(), config);
        }
        time = complete.Count == 0 ? "–" : Summary.Duration(TimeSpan.FromMilliseconds(complete.Average(x => x.DurationMs)));

        string accepted = "–", rejected = "–";
        if (rated.Count > 0)
        {
            var fixes = rated.Sum(x => x.Fixes);
            var rejects = rated.Sum(x => x.Rejects);
            accepted = $"{rated.Sum(x => x.AcceptedWrongly)} of {(fixes == 1 ? "1 fix" : $"{fixes} fixes")}";
            rejected = $"{rated.Sum(x => x.RejectedWrongly)} of {Summary.Plural(rejects, "reject")}";
        }
        return new ReviewerStatsRow(reviewer, model, runs.Count, rated.Count, usefulness, cost, time, accepted, rejected);
    }
}
