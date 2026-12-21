using System.Globalization;
using Bobar.Core.Model;

namespace Bobar.Core.State;

/// <summary>One reviewer on one axis of the leaderboard.</summary>
/// <param name="Reviewer">Its <see cref="ReviewerConfig.Identity"/>.</param>
/// <param name="Score">The fitted score: usefulness points for strength; the log of the time or cost ratio otherwise. Relative to its group's average.</param>
/// <param name="Se">The score's standard error.</param>
/// <param name="Tier">1 for reviewers no one beats on this axis; else one more than the highest tier among those that beat it.</param>
/// <param name="Runs">How many parallel runs compared it with another reviewer on this axis.</param>
/// <param name="Beats">The reviewers it is clearly better than on this axis.</param>
/// <param name="Group">Reviewers in different groups were never compared, not even through others; their scores don't compare.</param>
public sealed record AxisEntry(string Reviewer, double Score, double Se, int Tier, int Runs, IReadOnlyList<string> Beats, int Group, string ScoreText);

/// <summary>One axis: its entries best first.</summary>
public sealed record AxisRanking(string Name, string Hint, IReadOnlyList<AxisEntry> Entries, int Groups);

/// <param name="Pareto">Layers of the dominance order over all three axes: layer 1 are the reviewers no other beats on all three
/// (at least as good everywhere and better somewhere), layer 2 those beaten only by layer 1, and so on.</param>
/// <param name="Incomplete">Reviewers with an estimate on some axes but not all three (e.g. no cost: a subscription), so not in <paramref name="Pareto"/>.</param>
/// <param name="Runs">The parallel runs that fed it.</param>
public sealed record LeaderboardModel(IReadOnlyList<AxisRanking> Axes, IReadOnlyList<IReadOnlyList<string>> Pareto, IReadOnlyList<string> Incomplete, int Runs);

/// <summary>
/// The Model Leaderboard: reviewers compared head to head in parallel runs (same change, same author), so the task's difficulty
/// cancels out. Per pair of lanes in a run with different reviewers it takes the difference in usefulness (the author's per-reviewer
/// hindsight) and the log ratios of their time and cost. Per axis, it fits one score per reviewer by least squares over all those
/// differences, so reviewers that never met still compare through common opponents; a reviewer clearly beats another when its
/// score is more than two standard errors better. That is a partial order (shown as tiers); Pareto layers combine the three axes.
/// Derived from the runs each time, never stored. Pure.
/// </summary>
public static class Leaderboard
{
    public const string Strength = "Strength";
    public const string Time = "Time";
    public const string Cost = "Cost";

    /// <summary>The noise floor per axis (one standard deviation of a single comparison): usefulness points, log time, log cost.</summary>
    private static readonly Dictionary<string, double> Floor = new() { [Strength] = 1.0, [Time] = 0.25, [Cost] = 0.25 };

    /// <summary>One lane of one finished parallel run, as the leaderboard sees it.</summary>
    public sealed record Sample(string RunId, string Lane, string Reviewer, int? Usefulness, double? Seconds, double? Cost);

    private sealed record Obs(string A, string B, double D, string RunId);

    public static LeaderboardModel Build(IEnumerable<RunState> runs)
    {
        var samples = runs.SelectMany(Samples).ToList();
        var obs = new Dictionary<string, List<Obs>> { [Strength] = [], [Time] = [], [Cost] = [] };
        foreach (var run in samples.GroupBy(x => x.RunId))
        {
            var lanes = run.ToList();
            for (var i = 0; i < lanes.Count; i++)
                for (var j = i + 1; j < lanes.Count; j++)
                {
                    var (a, b) = (lanes[i], lanes[j]);
                    if (a.Reviewer == b.Reviewer) continue;
                    if (a.Usefulness is { } ua && b.Usefulness is { } ub) obs[Strength].Add(new(a.Reviewer, b.Reviewer, ua - ub, run.Key));
                    if (a.Seconds is { } ta && b.Seconds is { } tb) obs[Time].Add(new(a.Reviewer, b.Reviewer, Math.Log(ta / tb), run.Key));
                    if (a.Cost is { } ca && b.Cost is { } cb) obs[Cost].Add(new(a.Reviewer, b.Reviewer, Math.Log(ca / cb), run.Key));
                }
        }
        var axes = new List<AxisRanking>
        {
            Rank(Strength, "usefulness points vs the group's average (higher is better)", obs[Strength], higherIsBetter: true, Points),
            Rank(Time, "time vs the group's typical reviewer (lower is better)", obs[Time], higherIsBetter: false, Factor),
            Rank(Cost, "cost vs the group's typical reviewer (lower is better)", obs[Cost], higherIsBetter: false, Factor),
        };
        var (pareto, incomplete) = ParetoLayers(axes);
        return new LeaderboardModel(axes, pareto, incomplete, samples.Select(x => x.RunId).Distinct().Count());
    }

    /// <summary>
    /// A finished parallel run's lanes (cancelled runs are left out). Usefulness: the lane's hindsight rating. Time and cost: only
    /// when complete (the run didn't end in an error, the lane never dropped out) and, for cost, known and not a subscription.
    /// </summary>
    public static IEnumerable<Sample> Samples(RunState s)
    {
        if (!s.IsMulti || s.Finished is null || s.Finished.Outcome == Outcome.Cancelled) yield break;
        foreach (var lane in s.Lanes)
        {
            var cfg = s.Started!.ConfigOf(lane);
            var reviews = s.Rounds.Select(r => r.Reviews.GetValueOrDefault(lane)).OfType<ReviewReceived>().ToList();
            if (reviews.Count == 0) continue;
            var complete = s.Finished.Outcome != Outcome.Error && !s.Rounds.Any(r => r.Dropped.Any(d => d.Lane == lane));
            double? seconds = complete ? reviews.Sum(r => r.DurationMs) / 1000.0 : null;
            double? cost = complete && cfg.Kind is not (ReviewerKinds.Claude or ReviewerKinds.Fake) && reviews.All(r => r.CostUsd is not null)
                ? reviews.Sum(r => r.CostUsd!.Value) : null;
            yield return new Sample(s.RunId, lane, cfg.Identity, s.Hindsight?.Lanes?.GetValueOrDefault(lane)?.Usefulness,
                seconds > 0 ? seconds : null, cost > 0 ? cost : null);
        }
    }

    private static string Points(double score, double se) =>
        $"{(score >= 0 ? "+" : "−")}{Math.Abs(score).ToString("0.0", CultureInfo.InvariantCulture)} ± {se.ToString("0.0", CultureInfo.InvariantCulture)}";

    private static string Factor(double score, double se) =>
        $"{Math.Exp(score).ToString("0.00", CultureInfo.InvariantCulture)}× ± {((Math.Exp(se) - 1) * 100).ToString("0", CultureInfo.InvariantCulture)}%";

    private static AxisRanking Rank(string name, string hint, List<Obs> obs, bool higherIsBetter, Func<double, double, string> text)
    {
        var fit = Fit(obs, Floor[name]);
        var n = fit.Names.Count;
        double Good(int i) => higherIsBetter ? fit.Score[i] : -fit.Score[i];
        bool Beats(int a, int b) => fit.Group[a] == fit.Group[b] && Good(a) - Good(b) > 2 * fit.SeDiff(a, b);

        // Tiers: a reviewer's tier is one more than the highest tier among those that beat it. Beating implies a better
        // score, so going best first sees every reviewer after all that beat it.
        var order = Enumerable.Range(0, n).OrderByDescending(Good).ToList();
        var tier = new int[n];
        foreach (var v in order) tier[v] = 1 + order.Where(u => u != v && Beats(u, v)).Select(u => tier[u]).DefaultIfEmpty(0).Max();

        var runs = fit.Names.Select(r => obs.Where(o => o.A == r || o.B == r).Select(o => o.RunId).Distinct().Count()).ToList();
        var entries = order.Select(i => new AxisEntry(fit.Names[i], fit.Score[i], fit.Se(i), tier[i], runs[i],
            order.Where(j => Beats(i, j)).Select(j => fit.Names[j]).ToList(), fit.Group[i] + 1, text(fit.Score[i], fit.Se(i))))
            .OrderBy(e => e.Group).ThenBy(e => e.Tier).ThenByDescending(e => higherIsBetter ? e.Score : -e.Score).ToList();
        return new AxisRanking(name, hint, entries, fit.Groups);
    }

    /// <summary>The least squares fit of one axis: per reviewer a score, its connected group, and the covariance (σ²·L⁺).</summary>
    private sealed class FitResult
    {
        public List<string> Names { get; init; } = [];
        public double[] Score { get; init; } = [];
        public int[] Group { get; init; } = [];
        public int Groups { get; init; }
        public double[,] Pinv { get; init; } = new double[0, 0];
        public double Sigma2 { get; init; }
        public double Se(int i) => Math.Sqrt(Math.Max(0, Sigma2 * Pinv[i, i]));
        public double SeDiff(int a, int b) => Math.Sqrt(Math.Max(0, Sigma2 * (Pinv[a, a] + Pinv[b, b] - 2 * Pinv[a, b])));
    }

    /// <summary>
    /// Minimizes Σ (s_a − s_b − d)² over the observations, each group's scores averaging 0. The normal equations are L·s = b with L
    /// the comparison graph's Laplacian; L⁺ (its pseudo-inverse, per group (L + J/n)⁻¹ − J/n) gives both s and the covariance.
    /// σ² is the residual variance, but never below <paramref name="floor"/>² (a single comparison says little).
    /// </summary>
    private static FitResult Fit(List<Obs> obs, double floor)
    {
        var names = obs.SelectMany(o => new[] { o.A, o.B }).Distinct().Order(StringComparer.Ordinal).ToList();
        var n = names.Count;
        var idx = names.Select((x, i) => (x, i)).ToDictionary(p => p.x, p => p.i);
        var lap = new double[n, n];
        var b = new double[n];
        foreach (var o in obs)
        {
            int i = idx[o.A], j = idx[o.B];
            lap[i, i]++; lap[j, j]++; lap[i, j]--; lap[j, i]--;
            b[i] += o.D; b[j] -= o.D;
        }

        // Connected groups.
        var group = Enumerable.Repeat(-1, n).ToArray();
        var groups = 0;
        for (var start = 0; start < n; start++)
        {
            if (group[start] >= 0) continue;
            var stack = new Stack<int>([start]);
            group[start] = groups;
            while (stack.Count > 0)
            {
                var v = stack.Pop();
                for (var u = 0; u < n; u++)
                    if (lap[v, u] < 0 && group[u] < 0) { group[u] = groups; stack.Push(u); }
            }
            groups++;
        }
        var size = Enumerable.Range(0, groups).Select(g => group.Count(x => x == g)).ToArray();

        var m = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                m[i, j] = lap[i, j] + (group[i] == group[j] ? 1.0 / size[group[i]] : 0);
        var inv = Invert(m);
        var pinv = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                pinv[i, j] = inv[i, j] - (group[i] == group[j] ? 1.0 / size[group[i]] : 0);

        var score = new double[n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                score[i] += pinv[i, j] * b[j];

        var rss = obs.Sum(o => Math.Pow(score[idx[o.A]] - score[idx[o.B]] - o.D, 2));
        var dof = obs.Count - (n - groups);
        var sigma2 = Math.Max(dof > 0 ? rss / dof : 0, floor * floor);
        return new FitResult { Names = names, Score = score, Group = group, Groups = groups, Pinv = pinv, Sigma2 = sigma2 };
    }

    /// <summary>Gauss–Jordan with partial pivoting; the matrix is symmetric positive definite here.</summary>
    private static double[,] Invert(double[,] a)
    {
        var n = a.GetLength(0);
        var m = (double[,])a.Clone();
        var inv = new double[n, n];
        for (var i = 0; i < n; i++) inv[i, i] = 1;
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < n; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
            if (pivot != col)
                for (var c = 0; c < n; c++)
                {
                    (m[col, c], m[pivot, c]) = (m[pivot, c], m[col, c]);
                    (inv[col, c], inv[pivot, c]) = (inv[pivot, c], inv[col, c]);
                }
            var p = m[col, col];
            for (var c = 0; c < n; c++) { m[col, c] /= p; inv[col, c] /= p; }
            for (var r = 0; r < n; r++)
            {
                if (r == col || m[r, col] == 0) continue;
                var f = m[r, col];
                for (var c = 0; c < n; c++) { m[r, c] -= f * m[col, c]; inv[r, c] -= f * inv[col, c]; }
            }
        }
        return inv;
    }

    /// <summary>
    /// Pareto layers over the reviewers with all three axes: A dominates B when, in the same group on every axis, A's fitted score is at
    /// least as good on all three and better on one. That is a strict partial order; layer 1 is what nothing dominates, and so on.
    /// </summary>
    private static (List<IReadOnlyList<string>> Layers, List<string> Incomplete) ParetoLayers(List<AxisRanking> axes)
    {
        var byAxis = axes.Select(a => a.Entries.ToDictionary(e => e.Reviewer)).ToList();
        var all = byAxis.SelectMany(d => d.Keys).Distinct().Order(StringComparer.Ordinal).ToList();
        var full = all.Where(r => byAxis.All(d => d.ContainsKey(r))).ToList();
        var incomplete = all.Except(full).ToList();
        double Good(int axis, string r) => axis == 0 ? byAxis[axis][r].Score : -byAxis[axis][r].Score;
        bool Dominates(string a, string b)
        {
            var better = false;
            for (var x = 0; x < byAxis.Count; x++)
            {
                if (byAxis[x][a].Group != byAxis[x][b].Group) return false;
                var d = Good(x, a) - Good(x, b);
                if (d < -1e-9) return false;
                if (d > 1e-9) better = true;
            }
            return better;
        }
        var layers = new List<IReadOnlyList<string>>();
        var left = full.ToList();
        while (left.Count > 0)
        {
            var layer = left.Where(r => !left.Any(o => o != r && Dominates(o, r))).ToList();
            layers.Add(layer);
            left = left.Except(layer).ToList();
        }
        return (layers, incomplete);
    }
}
