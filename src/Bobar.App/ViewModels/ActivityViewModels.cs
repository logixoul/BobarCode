using System.Collections.ObjectModel;
using Bobar.Core.IO;
using Bobar.Core.Reviewers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bobar.App.ViewModels;

/// <summary>Where an activity view should scroll after its entries change.</summary>
public enum ActivityScroll { Follow, Top, End }

/// <summary>
/// Tails a reviewer.jsonl into entries. The log is append-only, so a refresh only adds entries; the earlier ones
/// keep their view model and with it their expanded state.
/// </summary>
public sealed partial class ActivityFeed
{
    private LogTail? _log;
    /// <summary>The "no activity" line shown while the log has nothing to show.</summary>
    private ActivityEntryViewModel? _placeholder;

    /// <summary>Raised after the entries changed; the view scrolls as asked (Follow: only if it was at the bottom).</summary>
    public event Action<ActivityScroll>? Changed;

    public ObservableCollection<ActivityEntryViewModel> Entries { get; } = [];

    /// <summary>Reads what was added to the log. Raises <see cref="Changed"/> when the entries changed.</summary>
    public void Refresh(string log, string noActivity, ActivityScroll scroll = ActivityScroll.Follow)
    {
        if (_log?.Path != log)
        {
            Clear();
            _log = new LogTail(log);
        }
        var added = ReviewerLogFormatter.Parse(_log.ReadNew()).Select(a => new ActivityEntryViewModel(a)).ToList();
        if (added.Count == 0)
        {
            if (Entries.Count > 0 && (_placeholder is null || _placeholder.Text == noActivity)) return;
            added.Add(new ActivityEntryViewModel(new(ActivityKind.Info, noActivity)));
        }
        if (_placeholder is not null) Entries.Clear();
        _placeholder = added is [{ Text: var text }] && text == noActivity ? added[0] : null;
        foreach (var e in added) Entries.Add(e);
        Changed?.Invoke(scroll);
    }

    /// <summary>Forgets everything, e.g. before showing another log.</summary>
    public void Clear()
    {
        _log = null;
        _placeholder = null;
        Entries.Clear();
    }

    [RelayCommand] private void ExpandAll() => SetExpanded(true);
    [RelayCommand] private void CollapseAll() => SetExpanded(false);

    private void SetExpanded(bool value)
    {
        foreach (var e in Entries.Where(e => e.CanExpand)) e.IsExpanded = value;
    }

    /// <summary>The log shown, as plain text with details expanded, for the clipboard (Copy log).</summary>
    public string PlainText() => _log is null ? "" : ReviewerLogFormatter.Render(RunFiles.ReadShared(_log.Path) ?? "") + '\n';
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
