using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Bobar.Core;
using Bobar.Core.IO;
using Bobar.Core.Model;

namespace Bobar.App.ViewModels;

/// <summary>
/// The reviewer picker that `bobar-cli pick` opens (`bobar --pick &lt;id&gt;`): the config's reviewers that aren't
/// hidden, each with its effort levels, the last pick for the same purpose preselected. OK or Cancel writes
/// picks/&lt;id&gt;.answer.json, which the waiting CLI reads; the window closes by itself if the CLI gives up.
/// </summary>
public sealed partial class PickerViewModel : ObservableObject
{
    private readonly BobarPaths _paths;
    private readonly Action<List<string>> _remember;
    private readonly Action _closed;
    private bool _answered;

    public string Id { get; }
    private readonly DateTimeOffset _until;
    public string Purpose { get; }
    public bool Multi { get; }
    public string Title => Multi ? $"Pick the models ({Purpose})" : $"Pick a reviewer ({Purpose})";
    public string Hint => Multi
        ? "Tick at least two models and pick each one's effort. Enter: OK, Esc: cancel."
        : "Pick the reviewer and its effort. Enter: OK, Esc: cancel.";
    /// <summary>A single-reviewer review pick: the picker picks one, so say how to run several in parallel.</summary>
    public string ParallelNote => Multi || Purpose.Contains("explore", StringComparison.Ordinal) ? ""
        : "For a parallel run, pass the list to the skill instead: /breview ds,sol@high";
    public bool HasParallelNote => ParallelNote.Length > 0;
    public ObservableCollection<PickRowViewModel> Rows { get; } = [];
    /// <summary>config.json couldn't be read: shown instead of the rows, and only Cancel works.</summary>
    public string? Error { get; }

    [ObservableProperty] public partial bool CanOk { get; private set; }
    /// <summary>OK couldn't write the answer: shown above the buttons, and the window stays open to retry or cancel.</summary>
    [ObservableProperty] public partial string? WriteError { get; private set; }

    /// <param name="last">The last pick for this purpose (specs, e.g. sol@high), or null.</param>
    /// <param name="remember">Stores the pick as the purpose's last one (gui.json).</param>
    /// <param name="closed">Called when the window closes.</param>
    public PickerViewModel(BobarPaths paths, string id, PickRequest request, List<string>? last, Action<List<string>> remember, Action closed)
    {
        _paths = paths;
        _remember = remember;
        _closed = closed;
        Id = id;
        Purpose = request.Purpose;
        Multi = request.Multi;
        _until = request.Until;
        AppConfig? config = null;
        try { config = ConfigStore.Parse(File.ReadAllText(paths.ConfigFile), paths.ConfigFile); }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException) { Error = ex.Message; }
        if (config is null) return;

        var lastByName = (last ?? []).Select(ReviewerEfforts.Split).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First().Effort);
        foreach (var (name, r) in config.Reviewers.Where(r => !r.Value.Hidden))
        {
            var price = config.Prices.TryGetValue(r.PriceKey, out var p) ? $"${Num(p.Input)} / ${Num(p.Output)}" : "";
            var row = new PickRowViewModel(this, name, r.Model, price, r.EffortLevels, r.Reasoning);
            if (lastByName.TryGetValue(name, out var effort))
            {
                if (effort is not null && row.Efforts.Contains(effort)) row.Effort = effort;
                row.IsPicked = Multi || !Rows.Any(x => x.IsPicked);
            }
            Rows.Add(row);
        }
        if (!Multi && !Rows.Any(x => x.IsPicked) && Rows.Count > 0) Rows[0].IsPicked = true;
        Update();
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A row was ticked or unticked: one reviewer at most unless Multi.</summary>
    internal void OnPicked(PickRowViewModel row)
    {
        if (!Multi && row.IsPicked)
            foreach (var other in Rows.Where(r => r != row && r.IsPicked)) other.IsPicked = false;
        Update();
    }

    private void Update() => CanOk = Error is null && Rows.Count(r => r.IsPicked) >= (Multi ? 2 : 1) && (Multi || Rows.Count(r => r.IsPicked) == 1);

    /// <summary>The CLI stopped waiting (its request is gone, or past its deadline when a killed CLI left it): the window closes without answering.</summary>
    public bool RequestGone => !File.Exists(_paths.PickRequestFile(Id)) || (_until != default && DateTimeOffset.Now > _until);

    public bool Ok()
    {
        if (!CanOk) return false;
        var picks = Rows.Where(r => r.IsPicked).Select(r => r.Spec).ToList();
        if (!Answer(new PickAnswer { Picks = picks })) return false;
        _remember(picks);
        return true;
    }

    /// <summary>The window closed (OK, Cancel, Esc, its close button, or the request gone): tells the CLI it was
    /// cancelled, unless it was answered already or stopped waiting.</summary>
    public void Closed()
    {
        Answer(new PickAnswer { Cancelled = true });
        _closed();
    }

    /// <summary>Writes the answer once; false when the write failed (<see cref="WriteError"/> says why).
    /// True when there's nothing to write: already answered, or the CLI stopped waiting.</summary>
    private bool Answer(PickAnswer answer)
    {
        if (_answered || RequestGone) return true;
        try { RunFiles.WriteJson(_paths.PickAnswerFile(Id), answer, BobarJson.Indented.PickAnswer, Redactor.None); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            WriteError = $"Could not write the answer ({e.Message}). Try again, or cancel.";
            return false;
        }
        _answered = true;
        return true;
    }
}

/// <summary>One reviewer in the picker.</summary>
public sealed partial class PickRowViewModel : ObservableObject
{
    private readonly PickerViewModel _owner;

    public string Name { get; }
    public string Model { get; }
    /// <summary>USD per 1M input / output tokens, or empty when the config has no price.</summary>
    public string Price { get; }
    public IReadOnlyList<string> Efforts { get; }
    /// <summary>More than one level to choose from; a single level is shown as plain text.</summary>
    public bool HasChoice => Efforts.Count > 1;
    public bool HasSingle => Efforts.Count == 1;

    [ObservableProperty] public partial bool IsPicked { get; set; }
    [ObservableProperty] public partial string? Effort { get; set; }

    /// <param name="configured">The config's effort, preselected when it's one of the levels.</param>
    public PickRowViewModel(PickerViewModel owner, string name, string model, string price, IReadOnlyList<string> efforts, string? configured)
    {
        _owner = owner;
        Name = name;
        Model = model;
        Price = price;
        Efforts = efforts;
        Effort = configured is not null && efforts.Contains(configured) ? configured : efforts.Count > 0 ? efforts[efforts.Count / 2] : null;
    }

    partial void OnIsPickedChanged(bool value) => _owner.OnPicked(this);

    /// <summary>The row's effort dropdown closed: ticks the row, even when the level chosen was the one already shown.</summary>
    public void EffortTouched()
    {
        if (!IsPicked && Efforts.Count > 0) IsPicked = true;
    }

    /// <summary>Choosing an effort picks the row too.</summary>
    partial void OnEffortChanged(string? value)
    {
        if (!IsPicked && HasChoice && value is not null && _owner.Rows.Contains(this)) IsPicked = true;
    }

    /// <summary>`sol@high`; just the shorthand for a reviewer that takes no effort (a fake one).</summary>
    public string Spec => ReviewerEfforts.Spec(Name, Effort);
}
