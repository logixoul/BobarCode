using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Bobar.App.ViewModels;
using Bobar.Core;
using Bobar.Core.Model;

namespace Bobar.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ApplyBackdrop();
        // The client area runs under the title bar: keep clear of the system's own buttons.
        // macOS has its window buttons on the left (over the sidebar), so the run's actions need no clearance on the right.
        if (OperatingSystem.IsMacOS())
        {
            MenuButton.Margin = new Thickness(72, 0, 0, 0);
            SidebarTitle.Margin = new Thickness(118, 0, 0, 0);
            RunActions.Margin = new Thickness(0, -4, 0, 0);
        }
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.SettingsRequested += svm => _ = new SettingsWindow { DataContext = svm }.ShowDialog(this);
                vm.ReviewersRequested += rvm => _ = new ReviewersWindow { DataContext = rvm }.ShowDialog(this);
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.Zoom)) ApplyZoom();
                    if (e.PropertyName == nameof(MainViewModel.ShownBackdrop)) ApplyBackdrop();
                };
                ApplyZoom();
                ApplyBackdrop();
            }
        };
        Closed += (_, _) =>
        {
            (DataContext as IDisposable)?.Dispose();
        };

        // Zoom the run's body only. Tunnel, so a focused TextBox or the ScrollViewer doesn't take the keys/wheel first.
        AddHandler(KeyDownEvent, OnZoomKey, RoutingStrategies.Tunnel);
        DetailScroll.AddHandler(PointerWheelChangedEvent, OnZoomWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
        DetailScroll.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty) ApplyZoom(); };
    }

    /// <summary>Windows: the blurred wallpaper (Avalonia's Mica, made bare by <see cref="WallpaperBrush"/>), Windows' own
    /// Mica, or Acrylic, with the tints that suit it. macOS: vibrancy; elsewhere TransparencyBackgroundFallback paints
    /// under the tints. Every backdrop here is composed by the OS, so it keeps up with the window as it moves.</summary>
    private void ApplyBackdrop()
    {
        if (!OperatingSystem.IsWindows())
        {
            SetTints("SidebarBg", "MainBg");
            TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur];
            return;
        }
        var pick = (DataContext as MainViewModel)?.ShownBackdrop ?? GuiBackdrop.Wallpaper;
        // Windows' Mica sits under Avalonia's surface: Avalonia only has to be see-through. Where Windows has no Mica
        // (before 11 22H2), fall back to Avalonia's backdrops rather than a bare see-through window.
        if (!SystemBackdrop.Set(this, pick == GuiBackdrop.Mica) && pick == GuiBackdrop.Mica) pick = GuiBackdrop.Wallpaper;
        if (pick == GuiBackdrop.Wallpaper) SetTints("SidebarWallpaperTint", "MainWallpaperTint");
        else SetTints("SidebarBg", "MainBg");
        TransparencyLevelHint = pick switch
        {
            GuiBackdrop.Mica => [WindowTransparencyLevel.Transparent],
            GuiBackdrop.Acrylic => [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur],
            _ => [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur],
        };
    }

    private void SetTints(string sidebar, string main)
    {
        SidebarTint.Bind(Border.BackgroundProperty, this.GetResourceObservable(sidebar));
        MainTint.Bind(Border.BackgroundProperty, this.GetResourceObservable(main));
    }

    /// <summary>Copy log: the button's Tag is the <see cref="ActivityFeed"/> it copies.</summary>
    private async void OnCopyActivity(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not ActivityFeed feed || Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(feed.PlainText()); }
        catch (Exception) { } // the clipboard can be locked by another process; nothing to do but let the user retry
    }

    /// <summary>At most one wheel step per interval: see <see cref="OnZoomWheel"/>.</summary>
    private static readonly TimeSpan WheelInterval = TimeSpan.FromMilliseconds(80);
    private long _lastWheelStep;

    private static KeyModifiers CommandKey => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>The level lives in the view model; the view only turns input into steps and applies it.</summary>
    private void StepZoom(double delta)
    {
        if (DataContext is MainViewModel vm) vm.Zoom = delta == 0 ? 1.0 : vm.Zoom + delta;
    }

    private void OnZoomKey(object? sender, KeyEventArgs e)
    {
        // Extra modifiers are allowed on purpose: Ctrl+Shift+= is how a US keyboard types Ctrl++.
        if ((e.KeyModifiers & CommandKey) == 0) return;
        switch (e.Key)
        {
            case Key.OemPlus or Key.Add: StepZoom(MainViewModel.ZoomStep); break;
            case Key.OemMinus or Key.Subtract: StepZoom(-MainViewModel.ZoomStep); break;
            case Key.D0 or Key.NumPad0: StepZoom(0); break;
            default: return;
        }
        // Handled even at a limit: these chords belong to zoom, nothing else in the window wants them.
        e.Handled = true;
    }

    private void OnZoomWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & CommandKey) == 0 || e.Delta.Y == 0) return;
        // A modified wheel is a zoom gesture: swallow it even when no step is applied (throttled, or at a limit),
        // or the body scrolls while you zoom.
        e.Handled = true;
        // Deltas have no portable unit (Windows: 1 per notch; macOS: a fraction per notch, or many small ones per
        // trackpad gesture), so step by time instead of by delta: one step per mouse notch, a bounded zoom per swipe.
        if (Stopwatch.GetElapsedTime(_lastWheelStep) < WheelInterval) return;
        _lastWheelStep = Stopwatch.GetTimestamp();
        StepZoom(Math.Sign(e.Delta.Y) * MainViewModel.ZoomStep);
    }

    private void ApplyZoom()
    {
        var z = (DataContext as MainViewModel)?.Zoom ?? 1.0;
        ZoomRoot.LayoutTransform = z == 1.0 ? null : new ScaleTransform(z, z);
        // A finite width, so text wraps and * columns work (the ScrollViewer would measure at infinite width).
        // The LTC lays its child out at Width / z, so the body is max(viewport / z, MinWidth) wide unscaled: it fills
        // the viewport at any zoom and scrolls sideways rather than squeezing below its minimum. Bounds is the usable
        // width because Fluent's scrollbars overlay the content.
        ZoomRoot.Width = Math.Max(DetailScroll.Bounds.Width, ZoomContent.MinWidth * z);
    }

    /// <summary>The reviewer picker for `bobar-cli pick` (null: its request is gone or already open). Not modal, so the runs stay browsable.</summary>
    public void ShowPicker(PickerViewModel? picker)
    {
        if (picker is null) return;
        var w = new PickerWindow { DataContext = picker };
        w.Show(this);
        w.Activate();
    }

    /// <summary>Brought to the front when a second launch (e.g. the CLI's `--run`) hands over.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        // Windows may refuse focus to a background process; a topmost flip still raises the window.
        Topmost = true;
        Topmost = false;
    }

    private async void OnCopyExchange(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not RunDetailViewModel vm || Clipboard is not { } clipboard) return;
        const string failed = "Could not copy: another program is holding the clipboard. Try again.";
        try
        {
            await clipboard.SetTextAsync(vm.ExchangeText());
            if (vm.Notice == failed) vm.Notice = "";
        }
        catch (Exception) { vm.Notice = failed; }
    }

    private void OnQuit(object? sender, RoutedEventArgs e) => Close();

    private void OnDeleteRun(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is RunItemViewModel item && DataContext is MainViewModel vm) vm.DeleteRun(item);
    }
}
