using System.Text.Json.Nodes;
using Bobar.Core.Loop;
using Bobar.Core.Model;

namespace Bobar.Core.Reviewers;

/// <summary>
/// Incremental reviewing (<see cref="ReviewerConfig.Incremental"/>, §5; experimental): wraps any reviewer so that it
/// returns one finding per reply, as soon as it has checked it. Each reply is validated (one repair turn if not),
/// its findings reported through <see cref="ReviewerCall.OnFinding"/> like streamed ones, and the session is resumed
/// for the next, until a reply has none. To the engine it looks like a streaming reviewer that ended with `DONE`.
/// The inner reviewer never gets `report_finding` (its calls carry no OnFinding): it returns plain findings JSON.
/// One instance serves one round, and keeps its progress across the engine's retries of that round's call (below).
/// </summary>
public sealed class IncrementalReviewer(IReviewer inner) : IReviewer
{
    public bool StreamsFindings => true;

    // Progress within the round: the last successful turn and the prompt sent after it (the turn in flight).
    private ReviewerResult? _last;
    private string? _pending;
    // Successful turns of every attempt in the round: all of them are billed.
    private TokenUsage _usage = new();
    private int _searches;
    private TimeSpan _duration;
    private readonly List<string> _models = [];

    public Task<ReviewerResult> RunAsync(ReviewerCall call, CancellationToken ct)
        => LoopAsync(call, c => inner.RunAsync(c, ct), ct);

    public Task<ReviewerResult> RepairAsync(ReviewerResult previous, string error, CancellationToken ct)
        => LoopAsync(previous.Call, c => inner.RepairAsync(previous with { Call = c }, error, ct), ct);

    private async Task<ReviewerResult> LoopAsync(ReviewerCall call, Func<ReviewerCall, Task<ReviewerResult>> first, CancellationToken ct)
    {
        // A call in a fresh session starts the round's findings over (the engine clears them), so the loop starts over too.
        // A call that resumes a session keeps them: if an earlier attempt got partway (a transient retry), carry on from
        // its last successful turn with the prompt that failed, instead of sending the round's prompt into the session again.
        if (call.ResumeSessionId is null) (_last, _pending) = (null, null);
        var innerCall = call with { OnFinding = null };
        var earlier = call.EarlierIds.ToHashSet();
        var prefix = call.IdPrefix.Length > 0 ? call.IdPrefix : $"R{call.Round}";
        var n = call.FirstFindingNumber - 1;

        async Task<ReviewerResult> Turn(Func<Task<ReviewerResult>> turn)
        {
            var r = await turn();
            _usage += r.Usage;
            _searches += r.WebSearches;
            _duration += r.Duration;
            foreach (var m in r.ResolvedModels) if (!_models.Contains(m)) _models.Add(m);
            return r;
        }

        // Continues the last turn's session with a new prompt (a repair, or "next finding").
        Task<ReviewerResult> Resume(ReviewerResult prev, string prompt)
        {
            (_last, _pending) = (prev, prompt);
            return Turn(() => inner.RunAsync(innerCall with { Prompt = prompt, ResumeSessionId = prev.SessionId }, ct));
        }

        var res = _last is { } last && _pending is { } pending ? await Resume(last, pending) : await Turn(() => first(innerCall));
        while (true)
        {
            var v = Validation.Review(res.Parsed, earlier);
            if (!v.Ok)
            {
                res = await Resume(res, PromptBuilder.Repair(v.ErrorText));
                v = Validation.Review(res.Parsed, earlier);
                if (!v.Ok)
                    throw new ReviewerException($"the reviewer's output was still invalid after a repair turn:\n{v.ErrorText}", final: true);
            }
            var batch = ((JsonObject)res.Parsed!)["findings"]!.AsArray().OfType<JsonObject>().ToList();
            if (batch.Count == 0) break;
            var recorded = new List<string>();
            foreach (var f in batch)
            {
                call.OnFinding?.Invoke(new StreamedFinding(++n, (JsonObject)f.DeepClone()));
                recorded.Add($"{prefix}.{n} ({f["title"]?.GetValue<string>().Trim()})");
            }
            res = await Resume(res, PromptBuilder.IncrementalNext(recorded));
        }
        (_last, _pending) = (null, null);
        return res with
        {
            Call = call,
            FinalText = "DONE",
            Parsed = null,
            Usage = _usage,
            WebSearches = _searches,
            Duration = _duration,
            ResolvedModels = [.. _models],
        };
    }
}
