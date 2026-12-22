using System.Collections.ObjectModel;
using Bobar.Core;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.Runs;
using Bobar.Core.State;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bobar.App.ViewModels;

/// <summary>
/// The decisions panel: one card per finding the author rejected in the last round, and per question the author
/// asked (`ask`) that is still open. Submit is enabled once every card has a choice; it writes decisions.json and
/// appends decisions_submitted.
/// </summary>
public sealed partial class DecisionsViewModel : ObservableObject
{
    private readonly RunPaths _run;
    private readonly Func<Redactor> _redactor;
    private readonly Action _afterSubmit;

    public string Key { get; }
    public ObservableCollection<DecisionCardViewModel> Cards { get; } = [];
    public string Heading { get; }

    [ObservableProperty] public partial string OverallComment { get; set; } = "";
    [ObservableProperty] public partial string Error { get; set; } = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] public partial bool AllChosen { get; set; }
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] public partial bool Busy { get; set; }

    /// <param name="drafts">The questions panel's cards: a question's choice and comment carry over to its card here.</param>
    public DecisionsViewModel(RunPaths run, RunState s, Func<Redactor> redactor, Action afterSubmit, IEnumerable<DecisionCardViewModel>? drafts = null)
    {
        _run = run;
        _redactor = redactor;
        _afterSubmit = afterSubmit;
        var aw = s.Awaiting!;
        Key = KeyOf(run, aw);
        var rejected = aw.Ids.Count - aw.Asked.Count;
        Heading = aw.Reason switch
        {
            AwaitReason.Deadlock => $"The reviewer and the author disagree on {Summary.Plural(rejected, "finding")}.",
            AwaitReason.Questions => "Nothing is left for the reviewer.",
            _ => rejected > 0 ? $"The round cap ({s.MaxRounds}) was reached with {Summary.Plural(rejected, "rejected finding")}." : $"The round cap ({s.MaxRounds}) was reached.",
        } + (aw.Asked.Count > 0 ? $" {Summary.Plural(aw.Asked.Count, "question")} from the author {(aw.Asked.Count == 1 ? "is" : "are")} still open." : "") + " Decide each one:";
        var rounds = RunReader.LoadRounds(run, s);
        foreach (var id in aw.Ids)
        {
            var thread = RunReader.Thread(rounds, id);
            if (thread.Count == 0) continue;
            var card = new DecisionCardViewModel(thread, asked: aw.Asked.Contains(id));
            if (drafts?.FirstOrDefault(d => d.Id == id) is { } draft) card.TakeDraft(draft);
            card.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DecisionCardViewModel.IsFix) or nameof(DecisionCardViewModel.IsDismiss)) UpdateAllChosen();
            };
            Cards.Add(card);
        }
        UpdateAllChosen();
    }

    public static string KeyOf(RunPaths run, AwaitingDecisions aw) => $"{run.RunId}|{aw.Round}|{string.Join(",", aw.Ids)}";

    private void UpdateAllChosen() => AllChosen = Cards.Count > 0 && Cards.All(c => c.IsFix || c.IsDismiss);

    private bool CanSubmit() => AllChosen && !Busy;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task Submit()
    {
        Busy = true;
        Error = "";
        try
        {
            var file = new DecisionsFile
            {
                Decisions = Cards.Select(c => new DecisionItem
                {
                    Id = c.Id,
                    Decision = c.IsFix ? UserDecision.Fix : UserDecision.Dismiss,
                    Comment = string.IsNullOrWhiteSpace(c.Comment) ? null : c.Comment.Trim(),
                }).ToList(),
                Comment = string.IsNullOrWhiteSpace(OverallComment) ? null : OverallComment.Trim(),
            };
            var err = await RunActions.SubmitDecisionsAsync(_run, file, _redactor(), TimeProvider.System);
            if (err is not null) Error = $"Could not submit: {err}";
            else _afterSubmit();
        }
        catch (IOException ex)
        {
            Error = $"Could not write decisions.json: {ex.Message}";
        }
        finally
        {
            Busy = false;
        }
    }
}

/// <summary>
/// One rejected finding, or one the author asked the user about, with its thread across rounds and a fix/dismiss choice.
/// A question during the loop (<see cref="AskedQuestionsViewModel"/>) has its own Send, and shows the answer once given.
/// </summary>
public sealed partial class DecisionCardViewModel : ObservableObject
{
    private readonly Func<DecisionCardViewModel, string?>? _send;
    public string Id { get; }
    public string Header { get; }
    public string Title { get; }
    public bool IsBug { get; }
    public bool IsRisk { get; }
    public bool IsDesign { get; }
    public bool IsNit { get; }
    public string Severity { get; }
    public string Explanation { get; }
    public string Refs { get; }
    public bool HasRefs => Refs.Length > 0;
    [ObservableProperty] public partial string AuthorReasoning { get; private set; }
    /// <summary>The author's response for its last finding is shown (not just a declared verdict).</summary>
    public bool HasResponse { get; private set; }
    /// <summary>The finding's earlier rounds, oldest first.</summary>
    public IReadOnlyList<ThreadItemViewModel> Thread { get; }
    public bool HasThread => Thread.Count > 0;
    /// <summary>The author asked the user about it (`ask`), rather than rejecting it.</summary>
    public bool IsAsked { get; }
    public string FixLabel { get; }
    public string DismissLabel { get; }
    /// <summary>Why the user is asked: plain text, empty for a rejected finding.</summary>
    public string Note { get; }
    public bool HasNote => Note.Length > 0;
    /// <summary>A question during the loop: it is answered on its own, with Send.</summary>
    public bool HasSend => _send is not null;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SendCommand))] public partial bool IsFix { get; set; }
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SendCommand))] public partial bool IsDismiss { get; set; }
    [ObservableProperty] public partial bool ShowComment { get; set; }
    [ObservableProperty] public partial string Comment { get; set; } = "";
    /// <summary>The answer the user gave during the loop, e.g. "You answered: fix it. …"; empty while open.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsOpen))] [NotifyCanExecuteChangedFor(nameof(SendCommand))] public partial string Answered { get; set; } = "";
    [ObservableProperty] public partial string Error { get; set; } = "";
    public bool IsOpen => Answered.Length == 0;

    /// <param name="asked">The author asked the user about it (`ask`).</param>
    /// <param name="send">For a question during the loop: sends the card's answer; returns an error, or null.</param>
    public DecisionCardViewModel(List<(StoredFinding Finding, AuthorResponseItem? Response)> thread, bool asked = false, Func<DecisionCardViewModel, string?>? send = null)
    {
        _send = send;
        IsAsked = asked;
        FixLabel = asked ? "Fix it" : "Fix it (side with the reviewer)";
        DismissLabel = asked ? "Don't fix it" : "Dismiss (side with the author)";
        var (f, resp) = thread[^1];
        Note = !asked ? "" : f.AskUser ? "The reviewer marked this one as yours to decide." : "The author is unsure and asks you to decide.";
        Id = f.Id;
        Severity = f.Severity.Name();
        Header = $"{f.Id}  {f.Title}";
        Title = $"{f.Id} · {f.Title}";
        IsBug = f.Severity == Core.Model.Severity.Bug;
        IsRisk = f.Severity == Core.Model.Severity.Risk;
        IsDesign = f.Severity == Core.Model.Severity.Design;
        IsNit = f.Severity == Core.Model.Severity.Nit;
        Explanation = f.Explanation;
        Refs = string.Join(", ", f.Refs) + string.Concat(f.Warnings.Select(w => $"   ({w})"));
        AuthorReasoning = "";
        TakeResponse(resp);
        Thread = thread.Take(thread.Count - 1).Select(t => new ThreadItemViewModel(
            $"{t.Finding.Id} [{t.Finding.Severity.Name()}] {t.Finding.Title}",
            t.Finding.Explanation.Trim(),
            t.Response is null ? "" : $"→ Author: {t.Response.Action.Name()}.",
            t.Response?.Reasoning?.Trim() ?? "")).ToList();
    }

    /// <summary>Shows the author's response once it comes. The card is updated in place, not rebuilt, so a comment being typed keeps focus.</summary>
    public void TakeResponse(AuthorResponseItem? resp)
    {
        HasResponse = resp is not null;
        AuthorReasoning = resp?.Reasoning ?? (IsAsked ? "(its reasoning comes with its response)" : "(no reasoning recorded)");
    }

    /// <summary>Takes over the choice and comment of the same question's card from the questions panel.</summary>
    public void TakeDraft(DecisionCardViewModel from) =>
        (IsFix, IsDismiss, Comment, ShowComment) = (from.IsFix, from.IsDismiss, from.Comment, from.ShowComment);

    partial void OnIsFixChanged(bool value)
    {
        if (value) IsDismiss = false;
    }

    partial void OnIsDismissChanged(bool value)
    {
        if (value) IsFix = false;
    }

    [RelayCommand]
    private void AddComment() => ShowComment = true;

    private bool CanSend() => _send is not null && IsOpen && (IsFix || IsDismiss);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private void Send()
    {
        try { Error = _send!(this) is { } err ? $"Could not send: {err}" : ""; }
        catch (IOException ex) { Error = $"Could not write user-answers.jsonl: {ex.Message}"; }
    }
}

/// <summary>
/// The questions the author asked during the loop (`ask`, in a response or declared with `review verdicts --ask`): one
/// card each, answered on its own with Send while the loop goes on (user-answers.jsonl). Cards are kept by id across
/// refreshes, so a choice or comment being typed survives them.
/// </summary>
public sealed partial class AskedQuestionsViewModel(RunPaths run, Func<Redactor> redactor, Action afterSend) : ObservableObject
{
    public ObservableCollection<DecisionCardViewModel> Cards { get; } = [];
    [ObservableProperty] public partial string Heading { get; set; } = "";
    [ObservableProperty] public partial bool HasCards { get; set; }

    public void Update(RunState s, IReadOnlyList<RoundData> rounds, LiveRound? live, UserQuestions q)
    {
        var wanted = new List<(string Id, bool Responded, Func<List<(StoredFinding, AuthorResponseItem?)>> Thread)>();
        foreach (var f in q.Asked) wanted.Add((f.Id, true, () => RunReader.Thread(rounds, f.Id)));
        // Declared with `review verdicts --ask`, before the author's response.
        if (live is not null)
        {
            var findings = rounds.FirstOrDefault(r => r.Number == live.Number)?.Review?.Findings ?? live.Streamed;
            foreach (var f in findings.Where(f => live.Verdicts.GetValueOrDefault(f.Id) == AuthorAction.Ask && wanted.All(w => w.Id != f.Id)))
                wanted.Add((f.Id, false, () => [.. f.PreviousId is { } p ? RunReader.Thread(rounds, p) : [], (f, null)]));
        }
        for (var i = Cards.Count - 1; i >= 0; i--)
            if (wanted.All(w => w.Id != Cards[i].Id)) Cards.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var card = Cards.FirstOrDefault(c => c.Id == wanted[i].Id);
            if (card is null)
            {
                var thread = wanted[i].Thread();
                if (thread.Count == 0) continue;
                card = new DecisionCardViewModel(thread, asked: true, send: Send);
                Cards.Insert(Math.Min(i, Cards.Count), card);
            }
            // A card declared with `--ask` gets the author's reasoning once the response brings it. It is updated in
            // place: replacing it would rebuild its controls and take focus from a comment being typed.
            else if (wanted[i].Responded && !card.HasResponse && wanted[i].Thread() is [.., (_, { } resp)])
                card.TakeResponse(resp);
            card.Answered = q.Answers.GetValueOrDefault(card.Id) is { } a
                ? $"You answered: {(a.Decision == UserDecision.Fix ? "fix it" : "don't fix it")}{(string.IsNullOrWhiteSpace(a.Comment) ? "" : $" ({a.Comment.Trim()})")}. "
                  + (q.Delivered.Contains(card.Id) ? "The author has your answer." : "The author gets it right away if its agent can listen for answers (Claude Code), else with its next result from BobarCode.")
                : "";
        }
        HasCards = Cards.Count > 0;
        var open = Cards.Count(c => c.IsOpen);
        Heading = open == 0 ? "The author's questions to you (all answered)"
            : $"The author asks you about {Summary.Plural(open, "finding")}. Answer whenever you like: the loop goes on meanwhile.";
    }

    private string? Send(DecisionCardViewModel c)
    {
        var err = RunActions.SubmitAnswer(run, new UserAnswer
        {
            T = DateTimeOffset.Now,
            Id = c.Id,
            Decision = c.IsFix ? UserDecision.Fix : UserDecision.Dismiss,
            Comment = string.IsNullOrWhiteSpace(c.Comment) ? null : c.Comment.Trim(),
        }, redactor());
        if (err is null) afterSend();
        return err;
    }
}

/// <summary>An earlier round of a finding: the labels are plain text, the explanation and reasoning Markdown.</summary>
public sealed record ThreadItemViewModel(string Header, string Explanation, string AuthorLine, string AuthorReasoning)
{
    public bool HasAuthorLine => AuthorLine.Length > 0;
    public bool HasAuthorReasoning => AuthorReasoning.Length > 0;
}
