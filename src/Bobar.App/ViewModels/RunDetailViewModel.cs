using System.Collections.ObjectModel;
using Bobar.Core;
using Bobar.Core.IO;
using Bobar.Core.Loop;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.Runs;
using Bobar.Core.State;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bobar.App.ViewModels;

/// <summary>The right pane for the selected run: the summary, a round's reviewer activity, Cancel.</summary>
public sealed partial class RunDetailViewModel(MainViewModel main, RunPaths run) : ObservableObject
{
    private int _eventCount = -1;
    private DateTime _cancelArmedUntil;

    public RunPaths Paths { get; } = run;
    private SummaryTableViewModel? _table;
    public SummaryTableViewModel Table => _table ??= new(ToggleActivity);
    public HindsightViewModel Hindsight { get; } = new();
    private List<RoundData> _rounds = [];
    /// <summary>decisions.json merged with the answers given during the loop, for display.</summary>
    private DecisionsFile? _decisions;
    private DecisionsFile? _decisionsFile;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    /// <summary>Set for a discussion: its table, solutions, questions and report replace the review table.</summary>
    [ObservableProperty] public partial DiscussViewModel? Discuss { get; set; }
    [ObservableProperty] public partial bool IsDiscuss { get; set; }
    [ObservableProperty] public partial bool CanCancel { get; set; }
    [ObservableProperty] public partial string CancelLabel { get; set; } = "Cancel run";
    [ObservableProperty] public partial string Notice { get; set; } = "";
    [ObservableProperty] public partial string StatusLabel { get; set; } = "";
    [ObservableProperty] public partial Avalonia.Media.IBrush BadgeBrush { get; set; } = Avalonia.Media.Brushes.Gray;
    [ObservableProperty] public partial bool ShowDecisions { get; set; }
    [ObservableProperty] public partial DecisionsViewModel? Decisions { get; set; }
    private AskedQuestionsViewModel? _questions;
    /// <summary>The author's questions during the loop (`ask`), answered one by one while it goes on.</summary>
    public AskedQuestionsViewModel Questions => _questions ??= new(Paths, () => main.Redactor, main.Refresh);
    [ObservableProperty] public partial bool ShowQuestions { get; set; }
    private long _answersLength = -1;
    private UserQuestions _userQuestions = UserQuestions.None;
    [ObservableProperty] public partial string Banner { get; set; } = "";

    private static string CommitsLabel(RunStarted st) => st.Commits.Count switch
    {
        0 => "",
        1 => $" · commit {st.Commits[0].Sha[..7]}",
        var n => $" · {n} commits {st.Commits[0].Sha[..7]}..{st.Commits[^1].Sha[..7]}",
    };

    public void Refresh(RunState s, RunStatusKind status)
    {
        Title = s.Label;
        var started = s.Started;
        Subtitle = started is null ? ""
            : s.IsDiscuss ? $"{(s.Repo.Length == 0 ? "no folder" : s.Repo)} · discussion between {string.Join(", ", started.Discussers.Select(d => d.Config.ModelWithEffort))} · {s.MaxRounds} rounds"
            : s.IsExplore ? $"{s.RepoName} · exploration by {started.ReviewerConfig.ModelWithEffort}"
            : started.IsMulti ? $"{s.RepoName}{CommitsLabel(started)} · {started.Lanes!.Count} reviewers in parallel: {string.Join(", ", started.Lanes.Select(l => $"{l.Id} · {l.Config.ModelWithEffort}"))} · max {s.MaxRounds} rounds"
            : $"{s.RepoName}{CommitsLabel(started)} · {started.ReviewerConfig.ModelWithEffort} · max {s.MaxRounds} rounds";
        StatusLabel = status.Label();
        BadgeBrush = RunItemViewModel.Badge(status);
        CanCancel = s.Finished is null;
        if (DateTime.UtcNow > _cancelArmedUntil) CancelLabel = "Cancel run";

        IsDiscuss = s.IsDiscuss;
        if (s.IsDiscuss)
        {
            Discuss ??= new DiscussViewModel(Paths, () => main.Redactor, main.Refresh);
            Discuss.Update(s);
            Banner = s.Phase == RunPhase.AwaitingAnswers && File.Exists(Paths.Answers)
                ? "Your answers are submitted. The author's session picks them up with `bobar-cli review wait`; if it's gone, run that yourself or tell Claude."
                : "";
            if (s.Events.Count != _eventCount)
            {
                _eventCount = s.Events.Count;
                var dh = s.Hindsight is null ? null : RunFiles.ReadJson(Paths.Hindsight, BobarJson.Compact.DiscussHindsightFile);
                Hindsight.Update(s.WantsHindsight, dh is null ? null
                    : new HindsightView(dh.Score, "", [], [], dh.Reason, dh.Notes));
            }
            return;
        }

        // The decisions panel: kept while the same decision is pending, so typed comments survive refreshes.
        var decisionsWritten = File.Exists(Paths.Decisions);
        if (s.Phase == RunPhase.AwaitingDecisions && s.Awaiting is { } aw && !decisionsWritten)
        {
            if (Decisions?.Key != DecisionsViewModel.KeyOf(Paths, aw))
                Decisions = new DecisionsViewModel(Paths, s, () => main.Redactor, main.Refresh, _questions?.Cards);
        }
        else Decisions = null;
        ShowDecisions = Decisions is not null;
        Banner = s.Phase == RunPhase.AwaitingDecisions && decisionsWritten
            ? "Your decisions are submitted. The author's session picks them up with `bobar-cli review wait`; if it's gone, run that yourself or tell Claude."
            : "";

        // decisions.json can land before its event (Submit couldn't take run.lock), so its arrival also reloads; so do the
        // user's answers during the loop (user-answers.jsonl), which have no event until the author gets them.
        var answersLength = Length(Paths.UserAnswers);
        if (s.Events.Count != _eventCount || decisionsWritten != (_decisionsFile is not null) || answersLength != _answersLength)
        {
            _eventCount = s.Events.Count;
            _answersLength = answersLength;
            _rounds = RunReader.LoadRounds(Paths, s);
            _decisionsFile = RunReader.LoadDecisions(Paths);
            _userQuestions = UserQuestions.Load(Paths, s, _rounds);
            _decisions = _userQuestions.MergedWith(_decisionsFile);
            var h = s.Hindsight is null ? null : RunReader.LoadHindsight(Paths);
            Hindsight.Update(s.WantsHindsight, h is null ? null : HindsightView.Build(h, _rounds, _decisions, s.Started));
        }
        var live = Live(s);
        ShowQuestions = s.Finished is null && s.Phase != RunPhase.AwaitingDecisions && !s.IsExplore;
        if (ShowQuestions) Questions.Update(s, _rounds, live, _userQuestions);
        ShowQuestions = ShowQuestions && Questions.HasCards;
        Table.Update(s.IsMulti
            ? SummaryTable.Build(s, _rounds, DateTimeOffset.Now, decisions: _decisions, live: live, laneActivity: LaneActivity(s), laneCost: LaneCosts(s))
            : SummaryTable.Build(s, _rounds, DateTimeOffset.Now, LastActivity(s), LiveCost(s), _decisions, live));
        UpdateActivity();
    }

    private (int Round, string? Lane)? _activityRound;

    /// <summary>The reviewer activity of the round whose Activity button you clicked, tailed while shown.</summary>
    public ActivityFeed Activity { get; } = new();

    [ObservableProperty] public partial bool HasActivity { get; set; }
    [ObservableProperty] public partial string ActivityTitle { get; set; } = "";

    /// <summary>Opens a round's activity below the table, or closes it if it is the one shown.</summary>
    private void ToggleActivity(RoundRowViewModel row)
    {
        if (_activityRound == (row.Number, row.Lane))
        {
            CloseActivity();
            return;
        }
        _activityRound = (row.Number, row.Lane);
        Activity.Clear();
        HasActivity = true;
        UpdateActivity(row.IsLive ? ActivityScroll.End : ActivityScroll.Top);
    }

    /// <summary>Keeps the shown round's activity current on each tick (live while its reviewer works).</summary>
    private void UpdateActivity(ActivityScroll scroll = ActivityScroll.Follow)
    {
        var row = Table.Rounds.FirstOrDefault(r => (r.Number, r.Lane) == _activityRound);
        foreach (var r in Table.Rounds) r.IsActivityOpen = r == row;
        if (_activityRound is not var (n, lane)) return;
        if (row is null)
        {
            CloseActivity();
            return;
        }
        ActivityTitle = $"Round {n}{(lane is null ? "" : $" · {row.Reviewer}")} · reviewer activity" + (row.IsLive ? " · live" : "");
        Activity.Refresh(Paths.Round(n, lane).ReviewerLog, row.IsLive ? "Waiting for activity…" : "(no activity was logged)", scroll);
    }

    [RelayCommand]
    private void CloseActivity()
    {
        _activityRound = null;
        HasActivity = false;
        Activity.Clear();
        foreach (var r in Table.Rounds) r.IsActivityOpen = false;
    }

    private (int Events, long Findings, long Verdicts, LiveRound? Live) _liveRound = (-1, -1, -1, null);

    /// <summary>The last round's streamed findings and declared verdicts, re-read only when those files grew or an event arrived.</summary>
    private LiveRound? Live(RunState s)
    {
        if (s.Finished is not null || s.CurrentRound is not { Response: null } r) return null;
        var rp = Paths.Round(r.Number);
        var findings = s.IsMulti ? r.Lanes.Sum(l => Length(Paths.Round(r.Number, l).Findings)) : Length(rp.Findings);
        var key = (s.Events.Count, findings, Length(rp.Verdicts));
        if (key != (_liveRound.Events, _liveRound.Findings, _liveRound.Verdicts))
            _liveRound = (key.Item1, key.Item2, key.Item3, LiveRound.Load(Paths, s, _rounds));
        return _liveRound.Live;
    }

    private static long Length(string path)
    {
        var f = new FileInfo(path);
        return f.Exists ? f.Length : 0;
    }

    private (string Path, long Length, IReadOnlyDictionary<string, Price>? Prices, double? Cost) _live;

    /// <summary>The round in progress's cost so far, recomputed only when its reviewer.jsonl grew or the prices were reloaded.</summary>
    private double? LiveCost(RunState s)
    {
        if (s.Phase != RunPhase.Reviewing || s.CurrentRound is not { } r || s.Started?.ReviewerConfig is not { Kind: ReviewerKinds.Pi } cfg) return null;
        var f = new FileInfo(Paths.Round(r.Number).ReviewerLog);
        if (!f.Exists) return null;
        var prices = main.Prices;
        if (_live.Path != f.FullName || _live.Length != f.Length || !ReferenceEquals(_live.Prices, prices))
            _live = (f.FullName, f.Length, prices, Pricing.LiveCost(cfg, RunFiles.ReadShared(f.FullName) ?? "", prices, main.PricePerSearch));
        return _live.Cost;
    }

    private readonly Dictionary<string, (long Length, IReadOnlyDictionary<string, Price>? Prices, double? Cost)> _laneLive = [];

    /// <summary>A parallel review: the cost so far of each Pi lane still reviewing in the round in progress.</summary>
    private Dictionary<string, double> LaneCosts(RunState s)
    {
        var costs = new Dictionary<string, double>();
        if (s.Phase != RunPhase.Reviewing || s.CurrentRound is not { } r) return costs;
        var prices = main.Prices;
        foreach (var lane in r.Lanes.Where(l => !r.LaneDone(l)))
        {
            var cfg = s.Started!.ConfigOf(lane);
            var f = new FileInfo(Paths.Round(r.Number, lane).ReviewerLog);
            if (cfg.Kind != ReviewerKinds.Pi || !f.Exists) continue;
            if (!_laneLive.TryGetValue(f.FullName, out var c) || c.Length != f.Length || !ReferenceEquals(c.Prices, prices))
                _laneLive[f.FullName] = c = (f.Length, prices, Pricing.LiveCost(cfg, RunFiles.ReadShared(f.FullName) ?? "", prices, main.PricePerSearch));
            if (c.Cost is { } v) costs[lane] = v;
        }
        return costs;
    }

    /// <summary>A parallel review: each lane's reviewer.jsonl mtime in the round in progress.</summary>
    private Dictionary<string, DateTimeOffset> LaneActivity(RunState s)
    {
        var d = new Dictionary<string, DateTimeOffset>();
        if (s.Phase != RunPhase.Reviewing || s.CurrentRound is not { } r) return d;
        foreach (var lane in r.Lanes)
        {
            var f = new FileInfo(Paths.Round(r.Number, lane).ReviewerLog);
            if (f.Exists) d[lane] = new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero);
        }
        return d;
    }

    /// <summary>reviewer.jsonl's mtime for the round in progress: how a stuck model shows up.</summary>
    private DateTimeOffset? LastActivity(RunState s)
    {
        if (s.Phase != RunPhase.Reviewing || s.CurrentRound is not { } r) return null;
        var f = new FileInfo(Paths.Round(r.Number).ReviewerLog);
        return f.Exists ? new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero) : null;
    }

    /// <summary>Two clicks within 4 s, so a stray click doesn't kill a review.</summary>
    [RelayCommand]
    private async Task Cancel()
    {
        if (DateTime.UtcNow > _cancelArmedUntil)
        {
            _cancelArmedUntil = DateTime.UtcNow.AddSeconds(4);
            CancelLabel = "Click again to cancel";
            return;
        }
        _cancelArmedUntil = DateTime.MinValue;
        CancelLabel = "Cancel run";
        var r = await RunActions.CancelAsync(Paths, main.Redactor, TimeProvider.System);
        Notice = r.Ok ? $"BobarCode {r.Message}." : $"Could not cancel: {r.Message}.";
        main.Refresh();
    }
}
