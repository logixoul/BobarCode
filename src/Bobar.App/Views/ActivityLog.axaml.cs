using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bobar.App.ViewModels;

namespace Bobar.App.Views;

/// <summary>A reviewer activity log (an <see cref="ActivityFeed"/>): follows its end while you're there, else offers to jump to it.</summary>
public partial class ActivityLog : UserControl
{
    private ActivityFeed? _feed;

    public ActivityLog()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_feed is not null) _feed.Changed -= OnChanged;
            _feed = DataContext as ActivityFeed;
            if (_feed is not null) _feed.Changed += OnChanged;
        };
        Scroll.ScrollChanged += (_, _) => JumpLatest.IsVisible = !AtBottom();
    }

    /// <summary>Content shorter than the viewport counts as the bottom.</summary>
    private bool AtBottom() => Scroll.Offset.Y >= Scroll.Extent.Height - Scroll.Viewport.Height - 4;

    /// <summary>Raised right after the entries changed, before layout, so the extent is still the old one: Follow scrolls
    /// only if you were at the bottom. Expanding an entry doesn't come through here, so it never yanks the view.</summary>
    private void OnChanged(ActivityScroll how)
    {
        if (how == ActivityScroll.Follow && !AtBottom()) return;
        // Loaded runs after layout (so the new extent is known) but before input.
        Dispatcher.UIThread.Post(() =>
        {
            if (how == ActivityScroll.Top) Scroll.ScrollToHome();
            else Scroll.ScrollToEnd();
        }, DispatcherPriority.Loaded);
    }

    private void OnJumpLatest(object? sender, RoutedEventArgs e) => Scroll.ScrollToEnd();
}
