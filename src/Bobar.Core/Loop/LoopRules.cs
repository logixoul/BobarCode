using Bobar.Core.Model;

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
}
