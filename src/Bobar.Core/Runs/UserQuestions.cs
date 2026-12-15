using System.Text.Json;
using Bobar.Core.IO;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.State;

namespace Bobar.Core.Runs;

/// <summary>A finding the author handed to the user (`ask`), in the round it was answered in.</summary>
public sealed record AskedFinding(int Round, StoredFinding Finding, AuthorResponseItem Response);

/// <summary>
/// The findings the author asked the user about (`ask`, in any round's response.json), the user's answers to them
/// (user-answers.jsonl, written by the GUI while the loop goes on) and which answers the author already has
/// (answers_delivered events).
/// </summary>
public sealed record UserQuestions(IReadOnlyList<AskedFinding> Asked, IReadOnlyDictionary<string, UserAnswer> Answers, IReadOnlySet<string> Delivered)
{
    public static readonly UserQuestions None = new([], new Dictionary<string, UserAnswer>(), new HashSet<string>());

    /// <summary>Asked findings the user hasn't answered yet.</summary>
    public List<AskedFinding> Pending => Asked.Where(a => !Answers.ContainsKey(a.Finding.Id)).ToList();

    /// <summary>Answers to asked findings that the author doesn't have yet, in the order the findings were asked.</summary>
    public List<(AskedFinding Asked, UserAnswer Answer)> Undelivered =>
        Asked.Where(a => !Delivered.Contains(a.Finding.Id) && Answers.ContainsKey(a.Finding.Id)).Select(a => (a, Answers[a.Finding.Id])).ToList();

    public static UserQuestions Load(RunPaths run, RunState s, IReadOnlyList<RoundData> rounds)
    {
        var asked = new List<AskedFinding>();
        foreach (var r in rounds)
        {
            if (r.Review is null || r.Response is null) continue;
            foreach (var resp in r.Response.Responses.Where(x => x.Action == AuthorAction.Ask))
                if (r.Review.Findings.FirstOrDefault(f => f.Id == resp.Id) is { } f) asked.Add(new(r.Number, f, resp));
        }
        var delivered = s.Delivered.SelectMany(d => d.Fix.Concat(d.Dismiss)).ToHashSet();
        return new(asked, ParseAnswers(RunFiles.ReadShared(run.UserAnswers)), delivered);
    }

    /// <summary>user-answers.jsonl folded: the first answer per id wins (the GUI locks a card once answered). Bad lines are skipped.</summary>
    public static Dictionary<string, UserAnswer> ParseAnswers(string? text)
    {
        var d = new Dictionary<string, UserAnswer>();
        foreach (var line in (text ?? "").Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            UserAnswer? a;
            try { a = JsonSerializer.Deserialize(line, BobarJson.Compact.UserAnswer); }
            catch (JsonException) { continue; }
            if (a is { Id.Length: > 0 }) d.TryAdd(a.Id, a);
        }
        return d;
    }

    public static string Line(UserAnswer a) => JsonSerializer.Serialize(a, BobarJson.Compact.UserAnswer);

    /// <summary>
    /// For display: decisions.json plus the answers given during the loop, as one decisions file (an id in both keeps
    /// its decisions.json entry). Null when there is neither.
    /// </summary>
    public DecisionsFile? MergedWith(DecisionsFile? decisions)
    {
        var asked = Asked.Select(a => a.Finding.Id).ToHashSet();
        var extra = Answers.Values.Where(a => asked.Contains(a.Id) && decisions?.Decisions.Any(d => d.Id == a.Id) != true)
            .Select(a => new DecisionItem { Id = a.Id, Decision = a.Decision, Comment = a.Comment }).ToList();
        if (extra.Count == 0) return decisions;
        return new DecisionsFile { Decisions = [.. decisions?.Decisions ?? [], .. extra], Comment = decisions?.Comment };
    }
}
