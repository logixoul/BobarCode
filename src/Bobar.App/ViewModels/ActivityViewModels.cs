using System.Collections.ObjectModel;
using Bobar.Core.IO;
using Bobar.Core.Reviewers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bobar.App.ViewModels;

/// <summary>Where an activity view should scroll after its entries change.</summary>
public enum ActivityScroll { Follow, Top, End }

/// <summary>
/// Tails a reviewer.jsonl into entries. They are diffed by value on each refresh (the log is append-only),
/// so unchanged ones keep their view model and with it their expanded state.
/// </summary>
public sealed partial class ActivityFeed
{
    private string? _log, _stamp;

    /// <summary>Raised after the entries changed; the view scrolls as asked (Follow: only if it was at the bottom).</summary>
    public event Action<ActivityScroll>? Changed;

    public ObservableCollection<ActivityEntryViewModel> Entries { get; } = [];

    /// <summary>Re-reads the log if it changed. Raises <see cref="Changed"/> when the entries changed.</summary>
    public void Refresh(string log, string noActivity, ActivityScroll scroll = ActivityScroll.Follow)
    {
        _log = log;
        var f = new FileInfo(log);
        var stamp = f.Exists ? $"{log}:{f.Length}:{f.LastWriteTimeUtc.Ticks}" : $"{log}:-";
        if (stamp == _stamp) return;
        _stamp = stamp;

        var text = RunFiles.ReadShared(log);
        List<ReviewerActivity> keys = string.IsNullOrEmpty(text) ? [new(ActivityKind.Info, noActivity)] : [.. ReviewerLogFormatter.Parse(text)];
        for (var i = 0; i < keys.Count; i++)
        {
            if (i < Entries.Count && Equals(Entries[i].Activity, keys[i])) continue;
            var item = new ActivityEntryViewModel(keys[i]);
            if (i < Entries.Count) Entries[i] = item;
            else Entries.Add(item);
        }
        while (Entries.Count > keys.Count) Entries.RemoveAt(Entries.Count - 1);
        Changed?.Invoke(scroll);
    }

    /// <summary>Forgets everything, e.g. before showing another log.</summary>
    public void Clear()
    {
        _log = _stamp = null;
        Entries.Clear();
    }

    [RelayCommand] private void ExpandAll() => SetExpanded(true);
    [RelayCommand] private void CollapseAll() => SetExpanded(false);

    private void SetExpanded(bool value)
    {
        foreach (var e in Entries.Where(e => e.CanExpand)) e.IsExpanded = value;
    }

    /// <summary>The log shown, as plain text with details expanded, for the clipboard (Copy log).</summary>
    public string PlainText() => _log is null ? "" : ReviewerLogFormatter.Render(RunFiles.ReadShared(_log) ?? "") + '\n';
}

/// <summary>One activity line; when it has a detail, a click on it shows or hides that detail.</summary>
public sealed partial class ActivityEntryViewModel(ReviewerActivity a) : ObservableObject
{
    internal ReviewerActivity Activity => a;
    public string Text => a.Text;
    public string? Detail => a.Detail;
    public bool CanExpand => a.Detail is not null;

    public bool IsText => a.Kind == ActivityKind.Text;
    public bool IsThinking => a.Kind == ActivityKind.Thinking;
    public bool IsToolCall => a.Kind == ActivityKind.ToolCall;
    public bool IsToolResult => a.Kind == ActivityKind.ToolResult;
    public bool IsError => a.Kind == ActivityKind.Error;
    public bool IsRetry => a.Kind == ActivityKind.Retry;
    public bool IsInfo => a.Kind == ActivityKind.Info;

    [ObservableProperty] public partial bool IsExpanded { get; set; }
}
