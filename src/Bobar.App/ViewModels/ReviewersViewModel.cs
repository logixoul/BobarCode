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
    public bool HasRows => Rows.Count > 0;
    public bool HasNotes => Notes.Count > 0;

    public ReviewersViewModel(IReadOnlyList<(RunPaths Paths, RunState State)> runs, Func<string, int?> rating, Action<string, int?> saveRating)
    {
        _saveRating = saveRating;
        _built = ReviewerStats.Build(runs.Select(r => r.State)).Select(r => new ReviewerRowViewModel(this, r, rating(r.Key))).ToList();
        Rows = Sorted();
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
            var reviewer = s.Started is { } st ? $"{st.Reviewer} ({st.ReviewerConfig.ModelShort})" : "?";
            var regrets = $"{h.AcceptedWrongly.Count} accepted wrongly · {h.RejectedWrongly.Count} rejected wrongly";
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
