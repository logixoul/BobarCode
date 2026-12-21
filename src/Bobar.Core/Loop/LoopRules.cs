using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.State;

namespace Bobar.Core.Loop;

public enum AfterResponse
{
    NextRound,
    AwaitDecisions,
    DoneCap,
    /// <summary>The author handed every finding to the user (`ask`), and the user has answered them all: nothing is left
    /// for the reviewer or the user.</summary>
    DoneSettled,
}

public enum AfterReview
{
    /// <summary>The author answers the round's findings.</summary>
    Respond,
    DoneClean,
    /// <summary>No findings, but the user hasn't answered some of the author's questions yet: they decide them now.</summary>
    AwaitQuestions,
}

/// <summary>How a parallel review ends once no lane goes on (or the cap is hit).</summary>
public enum ParallelEnd
{
    AwaitDecisions,
    DoneCap,
    /// <summary>Every lane's last review was clean.</summary>
    DoneClean,
    /// <summary>Nothing is left to decide, but some lane ended on findings the author handed to the user, who answered them.</summary>
    DoneSettled,
}

/// <summary>§5 as pure functions. The loop's end is decided here and nowhere else.</summary>
public static class LoopRules
{
    /// <summary>The stop table's "after review k" row. <paramref name="pendingQuestions"/> as in <see cref="Decide"/>.</summary>
    public static AfterReview AfterReview(int findings, int pendingQuestions = 0)
        => findings > 0 ? Loop.AfterReview.Respond : pendingQuestions > 0 ? Loop.AfterReview.AwaitQuestions : Loop.AfterReview.DoneClean;

    /// <summary>
    /// The stop table's "after response k" rows, top to bottom. Findings the author asked the user about (`ask`) sit out:
    /// they are neither fixes nor rejects. <paramref name="userFixes"/> counts the user's fix answers handed to the author
    /// with round k's findings (it applies them with its own fixes, so they count as fixes); <paramref name="pendingQuestions"/>
    /// the asked findings, of any round, the user hasn't answered yet. Wherever the loop ends, those are awaited too.
    /// </summary>
    public static (AfterResponse Step, AwaitReason? Reason) Decide(int round, int maxRounds, IReadOnlyList<StoredFinding> findings, IReadOnlyList<AuthorResponseItem> responses,
        int userFixes = 0, int pendingQuestions = 0)
    {
        var rejected = responses.Count(r => r.Action == AuthorAction.Reject);
        var accepted = responses.Count(r => r.Action == AuthorAction.Fix) + userFixes;
        var asked = responses.Where(r => r.Action == AuthorAction.Ask).Select(r => r.Id).ToHashSet();
        var argued = findings.Where(f => !asked.Contains(f.Id)).ToList();
        if (round >= maxRounds)
            return rejected > 0 || pendingQuestions > 0 ? (AfterResponse.AwaitDecisions, AwaitReason.Cap) : (AfterResponse.DoneCap, null);
        if (accepted >= 1) return (AfterResponse.NextRound, null);
        if (argued.Count > 0 && argued.All(f => f.Origin == FindingOrigin.Maintained))
            return (AfterResponse.AwaitDecisions, AwaitReason.Deadlock);
        // Every finding went to the user: there is nothing for the reviewer to look at again.
        if (rejected == 0) return pendingQuestions > 0 ? (AfterResponse.AwaitDecisions, AwaitReason.Questions) : (AfterResponse.DoneSettled, null);
        return (AfterResponse.NextRound, null);
    }

    /// <summary>
    /// Classifies round k's findings against earlier rounds and lists the withdrawn ones.
    /// <paramref name="rejectedLastRound"/> are the ids the author rejected in round k−1.
    /// </summary>
    public static (List<FindingOrigin> Origins, List<string> Withdrawn) Classify(IReadOnlyList<string?> previousIds, IReadOnlyCollection<string> rejectedLastRound)
    {
        var origins = previousIds
            .Select(p => p is null ? FindingOrigin.New : rejectedLastRound.Contains(p) ? FindingOrigin.Maintained : FindingOrigin.Repeated)
            .ToList();
        var referenced = previousIds.Where(p => p is not null).ToHashSet();
        var withdrawn = rejectedLastRound.Where(id => !referenced.Contains(id)).ToList();
        return (origins, withdrawn);
    }

    // ───────────── Parallel reviews: each lane follows the table on its own ─────────────

    /// <summary>
    /// Does a lane go on after the author's response to its findings in round k? The "after response" rows for the lane alone,
    /// without the cap (the run applies it) and without questions (they're the run's): it goes on when the author accepted one of
    /// its findings (or the user's fix answer to one of them came with the round), or rejected a new one; it leaves the loop
    /// deadlocked when it only maintained rejected findings, or settled when the author handed all of them to the user.
    /// </summary>
    public static bool LaneGoesOn(IReadOnlyList<StoredFinding> findings, IReadOnlyList<AuthorResponseItem> responses, int userFixes)
        => Decide(1, int.MaxValue, findings, responses, userFixes).Step == AfterResponse.NextRound;

    /// <summary>
    /// The end of a parallel review. <paramref name="capHit"/>: some lane would go on but round k is the cap. <paramref name="unresolved"/>:
    /// the findings rejected in each lane's last round, which the user decides (<see cref="Unresolved"/>); <paramref name="pendingQuestions"/>
    /// as in <see cref="Decide"/>; <paramref name="allClean"/>: every lane that didn't drop out ended on a clean review.
    /// </summary>
    public static (ParallelEnd End, AwaitReason? Reason) EndParallel(bool capHit, int unresolved, int pendingQuestions, bool allClean)
    {
        if (unresolved > 0 || pendingQuestions > 0)
            return (ParallelEnd.AwaitDecisions, capHit ? AwaitReason.Cap : unresolved > 0 ? AwaitReason.Deadlock : AwaitReason.Questions);
        if (capHit) return (ParallelEnd.DoneCap, null);
        return (allClean ? ParallelEnd.DoneClean : ParallelEnd.DoneSettled, null);
    }

    /// <summary>The lanes' last rounds: per lane that didn't drop out, the last round it was called in.</summary>
    private static IEnumerable<(string Lane, RoundState Round)> LastRounds(RunState s)
    {
        foreach (var lane in s.Lanes)
            if (s.Rounds.LastOrDefault(r => r.Lanes.Contains(lane)) is { } last && last.Reviews.ContainsKey(lane))
                yield return (lane, last);
    }

    /// <summary>The findings the author rejected in each lane's last round: what the reviewers and the author still disagree on.</summary>
    public static List<string> Unresolved(RunState s, IReadOnlyList<RoundData> rounds)
    {
        var ids = new List<string>();
        foreach (var (lane, last) in LastRounds(s))
        {
            var d = rounds.FirstOrDefault(x => x.Number == last.Number)?.ForLane(lane);
            ids.AddRange(d?.Response?.Responses.Where(x => x.Action == AuthorAction.Reject).Select(x => x.Id) ?? []);
        }
        return ids;
    }

    /// <summary>Every lane that didn't drop out ended on a review with no findings.</summary>
    public static bool AllClean(RunState s) => LastRounds(s).All(x => x.Round.Reviews[x.Lane].Counts.Total == 0);
}
