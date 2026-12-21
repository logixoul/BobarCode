using System.Text.RegularExpressions;
using Bobar.Core.Reviewers;

namespace Bobar.Core.Model;

/// <summary>
/// A parallel review's lanes (§5): lane ids are "a", "b"…, and a lane's finding ids carry its id after the round,
/// `R2a.3`. A single reviewer's ids (`R2.3`) have no lane.
/// </summary>
public static partial class LaneIds
{
    /// <summary>The most reviewers one run takes.</summary>
    public const int Max = 26;

    public static string Letter(int index) => ((char)('a' + index)).ToString();

    /// <summary>"R{k}" or, with a lane, "R{k}{lane}".</summary>
    public static string Prefix(int round, string? lane) => $"R{round}{lane}";

    /// <summary>The lane a finding id belongs to ("a" for `R2a.3`); null for a single reviewer's id (`R2.3`) or anything else.</summary>
    public static string? Of(string id) => LaneId().Match(id) is { Success: true } m && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^R\d+([a-z]*)\.\d+$")]
    private static partial Regex LaneId();
}

public static class RoundDataLanes
{
    /// <summary>One lane's part of a round: its findings, its withdrawals and the author's answers to its findings.</summary>
    public static RoundData ForLane(this RoundData r, string? lane)
    {
        if (lane is null) return r;
        bool Mine(string id) => LaneIds.Of(id) == lane;
        var review = r.Review is null ? null : new ReviewFile
        {
            Round = r.Review.Round,
            Findings = r.Review.Findings.Where(f => Mine(f.Id)).ToList(),
            Withdrawn = r.Review.Withdrawn.Where(Mine).ToList(),
        };
        var response = r.Response is null ? null : new ResponseFile { Responses = r.Response.Responses.Where(x => Mine(x.Id)).ToList() };
        return new RoundData(r.Number, review, response);
    }
}
