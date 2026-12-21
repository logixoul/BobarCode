using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bobar.Core;
using Bobar.Core.Runs;
using Bobar.Core.State;

namespace Bobar.App.ViewModels;

/// <summary>One hindsight in the Notes tab.</summary>
/// <param name="ShouldChange">A discussion hindsight's "what BobarCode should change", shown under its own label.</param>
public sealed record HindsightNoteViewModel(string Heading, string Rating, string Anchor, string Regrets, string Notes, string ShouldChange = "")
{
    public bool HasShouldChange => ShouldChange.Length > 0;
}

/// <summary>One reviewer on one leaderboard axis.</summary>
public sealed record LeaderboardEntryViewModel(string Tier, string Reviewer, string Score, string Runs, string Beats, string Group);

/// <summary>One leaderboard axis: strength, time or cost.</summary>
public sealed record LeaderboardAxisViewModel(string Name, string Hint, IReadOnlyList<LeaderboardEntryViewModel> Entries)
{
    public bool HasEntries => Entries.Count > 0;
    public bool IsEmpty => Entries.Count == 0;
}

/// <summary>One Pareto layer: "1", and its reviewers.</summary>
public sealed record ParetoLayerViewModel(string Layer, IReadOnlyList<string> Reviewers);

/// <summary>The Leaderboard tab: <see cref="Leaderboard"/>'s partial orders, as text.</summary>
public sealed class LeaderboardViewModel
{
    public IReadOnlyList<LeaderboardAxisViewModel> Axes { get; }
    public IReadOnlyList<ParetoLayerViewModel> Pareto { get; }
    public string Incomplete { get; }
    public string Summary { get; }
    public bool HasData { get; }
    public bool HasPareto => Pareto.Count > 0;
    public bool HasIncomplete => Incomplete.Length > 0;

    public LeaderboardViewModel(LeaderboardModel m)
    {
        HasData = m.Runs > 0;
        Summary = m.Runs == 1 ? "From 1 parallel run." : $"From {m.Runs} parallel runs.";
        Axes = m.Axes.Select(a => new LeaderboardAxisViewModel(a.Name, a.Hint, a.Entries.Select(e => new LeaderboardEntryViewModel(
            e.Tier.ToString(CultureInfo.InvariantCulture), e.Reviewer, e.ScoreText, e.Runs.ToString(CultureInfo.InvariantCulture),
            e.Beats.Count == 0 ? "–" : string.Join(", ", e.Beats), a.Groups > 1 ? $"group {e.Group}" : "")).ToList())).ToList();
        Pareto = m.Pareto.Select((l, i) => new ParetoLayerViewModel((i + 1).ToString(CultureInfo.InvariantCulture), l)).ToList();
        Incomplete = m.Incomplete.Count == 0 ? "" : $"Not on all three axes yet (e.g. no cost: a subscription, or no rating): {string.Join(", ", m.Incomplete)}.";
    }
}

/// <summary>One of a row's five stars: filled up to the row's rating.</summary>
public sealed partial class StarViewModel(ReviewerRowViewModel row, int n) : ObservableObject
{
    public int N { get; } = n;
    public bool Filled => row.Rating >= N;
    public string Glyph => Filled ? "★" : "☆";
    public string Tip => row.Rating == N ? "Clear your rating" : $"Rate {N} of 5";

    [RelayCommand]
    private void Rate() => row.Rate(N);

    internal void Changed()
    {
        OnPropertyChanged(nameof(Filled));
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(Tip));
    }
}

/// <summary>A Reviewers table row plus the user's own 1-5 star rating of it.</summary>
public sealed class ReviewerRowViewModel
{
    private readonly ReviewersViewModel _owner;
    public ReviewerStatsRow Stats { get; }
    public int? Rating { get; private set; }
    public IReadOnlyList<StarViewModel> Stars { get; }

    public ReviewerRowViewModel(ReviewersViewModel owner, ReviewerStatsRow stats, int? rating)
    {
        _owner = owner;
        Stats = stats;
        Rating = rating;
        Stars = Enumerable.Range(1, 5).Select(n => new StarViewModel(this, n)).ToList();
    }

    /// <summary>Clicking the current rating's star clears it.</summary>
    internal void Rate(int n)
    {
        Rating = Rating == n ? null : n;
        foreach (var s in Stars) s.Changed();
        _owner.RatingChanged(this);
    }
}

/// <summary>
/// The Reviewers window: per reviewer, the user's own star rating and the author's average usefulness rating next
/// to cost and time, highest-rated first, and every hindsight's notes, newest first. A snapshot taken when the
/// window opens, except for the ratings.
/// </summary>
public sealed partial class ReviewersViewModel : ObservableObject
{
    private readonly Action<string, int?> _saveRating;
    private readonly List<ReviewerRowViewModel> _built;

    /// <summary>Rated rows first, by rating; within a rating (and the unrated) in ReviewerStats' order.</summary>
    [ObservableProperty] public partial IReadOnlyList<ReviewerRowViewModel> Rows { get; private set; }
    public IReadOnlyList<HindsightNoteViewModel> Notes { get; }
    public LeaderboardViewModel Leaderboard { get; }
    public bool HasRows => Rows.Count > 0;
    public bool HasNotes => Notes.Count > 0;

    public ReviewersViewModel(IReadOnlyList<(RunPaths Paths, RunState State)> runs, Func<string, int?> rating, Action<string, int?> saveRating)
    {
        _saveRating = saveRating;
        _built = ReviewerStats.Build(runs.Select(r => r.State)).Select(r => new ReviewerRowViewModel(this, r, rating(r.Key))).ToList();
        Rows = Sorted();
        Leaderboard = new LeaderboardViewModel(Core.State.Leaderboard.Build(runs.Select(r => r.State)));
        var notes = new List<HindsightNoteViewModel>();
        foreach (var (paths, s) in runs.Where(r => r.State.Hindsight is not null).OrderByDescending(r => r.State.Hindsight!.T))
        {
            var when = s.StartedAt?.ToLocalTime().ToString("MMM d, HH:mm", CultureInfo.InvariantCulture) ?? s.RunId;
            if (s.IsDiscuss)
            {
                if (Core.IO.RunFiles.ReadJson(paths.Hindsight, Core.Model.BobarJson.Compact.DiscussHindsightFile) is not { } dh) continue;
                notes.Add(new HindsightNoteViewModel($"{s.Name} · {when} · discussion ({string.Join(", ", s.Discussers)})", Hindsight.Rating(dh.Score), "",
                    "", dh.Reason, dh.Notes));
                continue;
            }
            if (RunReader.LoadHindsight(paths) is not { } h) continue;
            var reviewer = s.Started is { } st ? st.IsMulti ? $"{st.Lanes!.Count} reviewers" : $"{st.Reviewer} ({st.ReviewerConfig.ModelShort})" : "?";
            var regrets = $"{h.AcceptedWrongly.Count} accepted wrongly · {h.RejectedWrongly.Count} rejected wrongly";
            if (h.Reviewers is { Count: > 0 } lanes)
                regrets = string.Join(", ", lanes.Select(x => $"{s.Started!.LaneLabel(x.Lane)} {Hindsight.Rating(x.Usefulness)}")) + " · " + regrets;
            notes.Add(new HindsightNoteViewModel($"{s.RepoName} · {when} · {reviewer}", Hindsight.Rating(h.Usefulness), Hindsight.Anchor(h.Usefulness), regrets, h.Notes));
        }
        Notes = notes;
    }

    private List<ReviewerRowViewModel> Sorted() => _built.OrderByDescending(r => r.Rating ?? 0).ToList(); // stable

    internal void RatingChanged(ReviewerRowViewModel row)
    {
        _saveRating(row.Stats.Key, row.Rating);
        Rows = Sorted();
    }
}
