using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bobar.App.ViewModels;

namespace Bobar.App.Views;

public partial class PickerWindow : Window
{
    private readonly DispatcherTimer _timer;

    public PickerWindow()
    {
        InitializeComponent();
        // The CLI deletes its request when it stops waiting (interrupted, timed out): nothing to answer any more.
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            if (DataContext is PickerViewModel { RequestGone: true }) Close();
        });
        _timer.Start();
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PickerViewModel vm && vm.Ok()) Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnEffortClosed(object? sender, EventArgs e) => ((sender as Control)?.DataContext as PickRowViewModel)?.EffortTouched();

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        (DataContext as PickerViewModel)?.Closed();
        base.OnClosed(e);
    }
}
