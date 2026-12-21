using System.Text.Json.Serialization;

namespace Bobar.Core.Model;

/// <summary>One line of events.jsonl (§10). Append-only; state is folded from it.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(RunStarted), "run_started")]
[JsonDerivedType(typeof(ReviewRequested), "review_requested")]
[JsonDerivedType(typeof(ReviewerRetry), "reviewer_retry")]
[JsonDerivedType(typeof(ReviewerRepair), "reviewer_repair")]
[JsonDerivedType(typeof(ReviewReceived), "review_received")]
[JsonDerivedType(typeof(ReviewerDropped), "reviewer_dropped")]
[JsonDerivedType(typeof(AuthorResponded), "author_responded")]
[JsonDerivedType(typeof(AwaitingDecisions), "awaiting_decisions")]
[JsonDerivedType(typeof(DecisionsSubmitted), "decisions_submitted")]
[JsonDerivedType(typeof(AnswersDelivered), "answers_delivered")]
[JsonDerivedType(typeof(RunFinished), "run_finished")]
[JsonDerivedType(typeof(HindsightSubmitted), "hindsight_submitted")]
[JsonDerivedType(typeof(DiscussRoundStarted), "discuss_round_started")]
[JsonDerivedType(typeof(DiscusserReplied), "discusser_replied")]
[JsonDerivedType(typeof(DiscusserRetry), "discusser_retry")]
[JsonDerivedType(typeof(DiscusserRepair), "discusser_repair")]
[JsonDerivedType(typeof(DiscusserDropped), "discusser_dropped")]
[JsonDerivedType(typeof(DiscussionEnded), "discussion_ended")]
[JsonDerivedType(typeof(QuestionsAsked), "questions_asked")]
[JsonDerivedType(typeof(AnswersSubmitted), "answers_submitted")]
public abstract record RunEvent
{
    public DateTimeOffset T { get; init; }
}

public sealed record RunStarted : RunEvent
{
    public string Repo { get; init; } = "";
    /// <summary>The diff base: HEAD at start, or the parent of --from (§6).</summary>
    public string Base { get; init; } = "";
    /// <summary>HEAD at start; seeds every snapshot's temp index. Empty in runs from before --from (then Base is HEAD).</summary>
    public string Seed { get; init; } = "";
    /// <summary>The commits under review (--from), oldest first. Empty for an uncommitted-only review.</summary>
    public List<CommitInfo> Commits { get; init; } = [];
    public string Reviewer { get; init; } = "";
    public ReviewerConfig ReviewerConfig { get; init; } = new();
    public int MaxRounds { get; init; }
    /// <summary><see cref="RunKinds.Explore"/>, <see cref="RunKinds.Discuss"/>, or <see cref="RunKinds.Plan"/> for a review of a plan
    /// (which runs as any review); null for a review of code (and in older runs).</summary>
    public string? Kind { get; init; }
    /// <summary>The run's display name: a review's `--name`, else the run id's name part (the repo dir name, or a discussion's topic slug). Null in older runs.</summary>
    public string? Name { get; init; }
    /// <summary>The project the repo belongs to (the main checkout's folder name, shared by its worktrees); the GUI groups runs by it. Null in older runs and outside git.</summary>
    public string? Project { get; init; }
    /// <summary>A discussion only: its participants, in --models order. (Reviewer is then their shorthands joined with commas.)</summary>
    public List<Discusser> Discussers { get; init; } = [];
    /// <summary>A discussion only: the images attached to the question, as file names in the run's attachments dir.</summary>
    public List<string> Images { get; init; } = [];
    /// <summary>A review with several reviewers in parallel (`--reviewer a,b`): one lane each, ids "a", "b"…, in the order given.
    /// Null for a single reviewer. Reviewer is then their specs joined with ", ", and ReviewerConfig is lane a's.</summary>
    public List<Lane>? Lanes { get; init; }

    /// <summary>Several reviewers in parallel (§5a lanes).</summary>
    [JsonIgnore] public bool IsMulti => Lanes is { Count: > 0 };

    /// <summary>The config of a lane's reviewer (null lane: the run's single reviewer).</summary>
    public ReviewerConfig ConfigOf(string? lane) => lane is not null && Lanes?.FirstOrDefault(l => l.Id == lane) is { } l ? l.Config : ReviewerConfig;

    /// <summary>"a · sol@high", or the single reviewer's shorthand.</summary>
    public string LaneLabel(string? lane) => lane is not null && Lanes?.FirstOrDefault(l => l.Id == lane) is { } l ? $"{l.Id} · {l.Spec}" : Reviewer;
}

/// <summary>One reviewer of a parallel review: its lane id ("a", "b"…), its spec as given (`sol@high`) and its resolved config.</summary>
public sealed record Lane
{
    public string Id { get; init; } = "";
    public string Shorthand { get; init; } = "";
    /// <summary>As passed to --reviewer, e.g. `sol@high`.</summary>
    public string Spec { get; init; } = "";
    public ReviewerConfig Config { get; init; } = new();
}

public sealed record Discusser
{
    public string Shorthand { get; init; } = "";
    public ReviewerConfig Config { get; init; } = new();
}

public static class RunKinds
{
    /// <summary>One reviewer call over the whole repo, no diff, no rounds after it (`explore start`).</summary>
    public const string Explore = "explore";
    /// <summary>Several models discuss a question over a fixed number of rounds; the author synthesizes a report (`discuss start`).
    /// Repo is the discussion's folder (--dir), or empty without one; MaxRounds is its number of rounds.</summary>
    public const string Discuss = "discuss";
    /// <summary>A review of a plan file (`review start --plan`, from /bplan). It runs as any review; only the GUI's label differs.</summary>
    public const string Plan = "plan";
}

public sealed record CommitInfo
{
    public string Sha { get; init; } = "";
    public string Message { get; init; } = "";
    [JsonIgnore] public string Subject => Message.Split('\n', 2)[0].Trim();
}

public sealed record ReviewRequested : RunEvent
{
    public int Round { get; init; }
    /// <summary>A parallel review: the lanes called this round (those still in the loop). Null for a single reviewer.</summary>
    public List<string>? Lanes { get; init; }
}

public sealed record ReviewerRetry : RunEvent
{
    public int Round { get; init; }
    /// <summary>A parallel review's lane; null for a single reviewer.</summary>
    public string? Lane { get; init; }
    public string Reason { get; init; } = "";
    public int DelaySeconds { get; init; }
    /// <summary>The previous round's session couldn't be resumed; the call is redone in a fresh session with the full prompt.</summary>
    public bool Fresh { get; init; }
}

/// <summary>Not in the spec's table: the repair turn (§7) made visible in the feed.</summary>
public sealed record ReviewerRepair : RunEvent
{
    public int Round { get; init; }
    public string? Lane { get; init; }
    public string Error { get; init; } = "";
}

public sealed record ReviewReceived : RunEvent
{
    public int Round { get; init; }
    /// <summary>A parallel review's lane; null for a single reviewer.</summary>
    public string? Lane { get; init; }
    public SeverityCounts Counts { get; init; } = new();
    public int Maintained { get; init; }
    public int New { get; init; }
    public int Repeated { get; init; }
    public int Withdrawn { get; init; }
    /// <summary>Per-finding id/severity/origin, so the feed can say "1 risk (maintained)".</summary>
    public List<FindingBrief> Findings { get; init; } = [];
    public long DurationMs { get; init; }
    public TokenUsage Usage { get; init; } = new();
    public double? CostUsd { get; init; }
    public string RequestedModel { get; init; } = "";
    public List<string> ResolvedModels { get; init; } = [];
    public string? RequestedReasoning { get; init; }
    public string? EffectiveReasoning { get; init; }
    public bool Repaired { get; init; }
    /// <summary>The reviewer's session; the next round resumes it.</summary>
    public string? SessionId { get; init; }
    /// <summary>Pi `web_search` calls, included in CostUsd at webSearch.pricePerCall each.</summary>
    public int WebSearches { get; init; }
}

/// <summary>A parallel review's reviewer failed for good this round (after the retry and the repair turn): its lane leaves the loop.
/// The run goes on with the others; only when every lane of a round fails does it end as an error.</summary>
public sealed record ReviewerDropped : RunEvent
{
    public int Round { get; init; }
    public string Lane { get; init; } = "";
    public string Reason { get; init; } = "";
}

public sealed record FindingBrief
{
    public string Id { get; init; } = "";
    public Severity Severity { get; init; }
    public FindingOrigin Origin { get; init; }
}

public sealed record AuthorResponded : RunEvent
{
    public int Round { get; init; }
    public SeverityCounts Fix { get; init; } = new();
    public int Rejected { get; init; }
    /// <summary>Findings the author handed to the user (`ask`).</summary>
    public int Asked { get; init; }
    /// <summary>A parallel review: the fix and reject counts per lane. Null for a single reviewer.</summary>
    public Dictionary<string, LaneTally>? Lanes { get; init; }
}

public sealed record LaneTally
{
    public int Fix { get; init; }
    public int Rejected { get; init; }
}

public sealed record AwaitingDecisions : RunEvent
{
    public int Round { get; init; }
    public List<string> Ids { get; init; } = [];
    public AwaitReason Reason { get; init; }
    /// <summary>The ids among <see cref="Ids"/> that the author asked the user about (`ask`, any round) and the user hasn't
    /// answered yet; the rest are findings the author rejected in the last round.</summary>
    public List<string> Asked { get; init; } = [];
}

public sealed record DecisionsSubmitted : RunEvent
{
    public int Fix { get; init; }
    public int Dismiss { get; init; }
}

/// <summary>
/// The CLI passed the user's answers (user-answers.jsonl) to findings the author asked about on to the author, in the
/// result that ended round <see cref="Round"/>'s review (or ended the loop). Fix answers handed over with a round's findings
/// count as fixes for §5, so the next review sees them.
/// </summary>
public sealed record AnswersDelivered : RunEvent
{
    public int Round { get; init; }
    public List<string> Fix { get; init; } = [];
    public List<string> Dismiss { get; init; } = [];
}

public sealed record RunFinished : RunEvent
{
    public Outcome Outcome { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>After the run ended: the author's hindsight (hindsight.json). A later one replaces an earlier one.</summary>
public sealed record HindsightSubmitted : RunEvent
{
    public int Usefulness { get; init; }
    public int AcceptedWrongly { get; init; }
    public int RejectedWrongly { get; init; }
    /// <summary>A parallel review: each rated lane's usefulness (as if it had been the only reviewer) and its regret counts.</summary>
    public Dictionary<string, LaneScore>? Lanes { get; init; }
}

public sealed record LaneScore
{
    public int Usefulness { get; init; }
    public int AcceptedWrongly { get; init; }
    public int RejectedWrongly { get; init; }
}

// ── Discussions (§8b) ──

public sealed record DiscussRoundStarted : RunEvent
{
    public int Round { get; init; }
    /// <summary>The discussers called in this round (those that haven't dropped out).</summary>
    public List<string> Live { get; init; } = [];
}

public sealed record DiscusserReplied : RunEvent
{
    public int Round { get; init; }
    public string Discusser { get; init; } = "";
    public long DurationMs { get; init; }
    public TokenUsage Usage { get; init; } = new();
    public double? CostUsd { get; init; }
    public string RequestedModel { get; init; } = "";
    public List<string> ResolvedModels { get; init; } = [];
    public string? RequestedReasoning { get; init; }
    public string? EffectiveReasoning { get; init; }
    public bool Repaired { get; init; }
    public string? SessionId { get; init; }
    public int WebSearches { get; init; }
    public int SolutionChars { get; init; }
    /// <summary>Who it sent messages to (as written, so possibly undelivered names).</summary>
    public List<string> MessagesTo { get; init; } = [];
}

public sealed record DiscusserRetry : RunEvent
{
    public int Round { get; init; }
    public string Discusser { get; init; } = "";
    public string Reason { get; init; } = "";
    public int DelaySeconds { get; init; }
    /// <summary>Its previous session couldn't be resumed; the call is redone in a fresh session with the full context.</summary>
    public bool Fresh { get; init; }
}

public sealed record DiscusserRepair : RunEvent
{
    public int Round { get; init; }
    public string Discusser { get; init; } = "";
    public string Error { get; init; } = "";
}

/// <summary>A discusser failed for good (after the retry and the repair turn); it takes no further part.</summary>
public sealed record DiscusserDropped : RunEvent
{
    public int Round { get; init; }
    public string Discusser { get; init; } = "";
    public string Reason { get; init; } = "";
}

/// <summary>The rounds are over: after the last one, or early when fewer than two discussers were left.</summary>
public sealed record DiscussionEnded : RunEvent
{
    public int Round { get; init; }
    public List<string> Live { get; init; } = [];
    public bool Early { get; init; }
}

public sealed record QuestionsAsked : RunEvent
{
    public int Count { get; init; }
}

public sealed record AnswersSubmitted : RunEvent
{
    public int Count { get; init; }
}

public sealed record SeverityCounts
{
    public int Bug { get; init; }
    public int Risk { get; init; }
    public int Design { get; init; }
    public int Nit { get; init; }

    [JsonIgnore] public int Total => Bug + Risk + Design + Nit;

    public int this[Severity s] => s switch
    {
        Severity.Bug => Bug,
        Severity.Risk => Risk,
        Severity.Design => Design,
        _ => Nit,
    };

    public static SeverityCounts Of(IEnumerable<Severity> items)
    {
        int b = 0, r = 0, d = 0, n = 0;
        foreach (var s in items)
        {
            switch (s)
            {
                case Severity.Bug: b++; break;
                case Severity.Risk: r++; break;
                case Severity.Design: d++; break;
                default: n++; break;
            }
        }
        return new SeverityCounts { Bug = b, Risk = r, Design = d, Nit = n };
    }
}

public sealed record TokenUsage
{
    public long Input { get; init; }
    public long Output { get; init; }
    public long CacheRead { get; init; }
    public long CacheWrite { get; init; }

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) => new()
    {
        Input = a.Input + b.Input,
        Output = a.Output + b.Output,
        CacheRead = a.CacheRead + b.CacheRead,
        CacheWrite = a.CacheWrite + b.CacheWrite,
    };
}
