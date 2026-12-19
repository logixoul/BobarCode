using System.Text.RegularExpressions;
using Bobar.Core.IO;
using Bobar.Core.Model;
using Bobar.Core.State;
using static Bobar.Core.Loop.CommandResult;

namespace Bobar.Core.Loop;

public sealed partial class ReviewEngine
{
    private static readonly Regex PurposeRe = new("^[a-z0-9-]{1,40}$");

    // ───────────────────────────── pick ─────────────────────────────

    /// <summary>
    /// Asks the user in BobarCode which reviewer (or, with <paramref name="multi"/>, which models) to use and at
    /// what effort: writes picks/&lt;id&gt;.request.json, opens the GUI on it (`bobar --pick &lt;id&gt;`, handed to the
    /// running GUI if there is one) and waits for the answer file the GUI writes next to it. Like decisions.json,
    /// the files are the only channel. Prints the specs (`sol@high`) for the author to pass to `start`.
    /// </summary>
    /// <param name="purpose">What the pick is for (e.g. "breview"): the GUI remembers the last pick per purpose.</param>
    public async Task<CommandResult> PickAsync(string purpose, bool multi, CancellationToken ct)
    {
        AppConfig config;
        try { config = ConfigStore.Load(Paths); }
        catch (ConfigException ex) { return Fail(ex.Message); }
        if (!PurposeRe.IsMatch(purpose)) return Fail($"--for '{purpose}' must be 1 to 40 characters of a-z, 0-9 and '-'.");
        var shown = config.Reviewers.Count(r => !r.Value.Hidden);
        if (shown < (multi ? 2 : 1))
            return Fail($"{Paths.ConfigFile} has {Summary.Plural(shown, "reviewer")} that isn't hidden; the picker needs {(multi ? "two" : "one")}.");
        if (o.OpenPicker is null) return Fail("There is no BobarCode GUI to pick in: name the reviewer instead.");

        SweepStalePicks();
        var id = $"{Now.ToLocalTime():yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..22];
        var request = Paths.PickRequestFile(id);
        var answer = Paths.PickAnswerFile(id);
        var deadline = Now + o.PickTimeout;
        RunFiles.WriteJson(request, new PickRequest { T = Now, Purpose = purpose, Multi = multi, Until = deadline }, BobarJson.Indented.PickRequest, Redactor.None);
        try
        {
            try { o.OpenPicker(id); }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return Fail($"Could not open BobarCode to pick in ({ex.Message}): name the reviewer instead.");
            }
            o.Progress.WriteLine(multi ? "Waiting for the user to pick the models in BobarCode..." : "Waiting for the user to pick a reviewer in BobarCode...");
            PickAnswer? picked = null;
            while (picked is null)
            {
                if (File.Exists(answer)) picked = RunFiles.ReadJson(answer, BobarJson.Compact.PickAnswer);
                if (picked is not null) break;
                if (Now > deadline)
                    return Fail($"Nobody picked in BobarCode within {o.PickTimeout.TotalMinutes:0} minutes. Ask the user which reviewer to use, or run `pick` again.");
                await Task.Delay(o.WaitPollInterval, ct);
            }
            if (picked.Cancelled)
                return new(Statuses.Cancelled, null, null, "The user cancelled the pick in BobarCode. Run nothing else: tell them.", 1);
            return CheckPicks(config, picked.Picks, multi) is { } bad
                ? Fail($"BobarCode answered the pick with {string.Join(",", picked.Picks)}, which doesn't work: {bad}")
                : new(Statuses.Picked, null, null, PickedBody(picked.Picks, multi), 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new(Statuses.Cancelled, null, null, "Interrupted before the user picked.", 1);
        }
        finally
        {
            // The GUI closes its picker once the request is gone, so an interrupted pick doesn't linger there.
            TryDelete(request);
            TryDelete(answer);
        }
    }

    /// <summary>Pick files a killed CLI left behind (its `finally` never ran): older than a day, so no live pick's.</summary>
    private void SweepStalePicks()
    {
        if (!Directory.Exists(Paths.PicksDir)) return;
        foreach (var f in Directory.EnumerateFiles(Paths.PicksDir))
            if (File.GetLastWriteTimeUtc(f) < Now.UtcDateTime - TimeSpan.FromDays(1)) TryDelete(f);
    }

    /// <summary>Why the GUI's answer can't be used, or null.</summary>
    private string? CheckPicks(AppConfig config, List<string> picks, bool multi)
    {
        if (multi ? picks.Count < 2 : picks.Count != 1) return multi ? "a discussion needs at least two models." : "it must be exactly one reviewer.";
        foreach (var p in picks)
            if (ResolveReviewer(config, p, multi ? "model" : "reviewer", out var err) is null) return err;
        return multi ? CheckDiscussers(picks.Select(p => ReviewerEfforts.Split(p).Name).ToList()) : null;
    }

    private static string PickedBody(List<string> picks, bool multi)
    {
        var joined = string.Join(",", picks);
        return $"PICKED: {joined}\n\n" + (multi
            ? $"Pass it on as `--models {joined}`."
            : $"Pass it on as `--reviewer {joined}`.");
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
