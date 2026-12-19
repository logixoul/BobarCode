using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Bobar.App.ViewModels;
using Bobar.App.Views;
using Bobar.Core;

namespace Bobar.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Before the window: it takes the brush when it's made.
            if (OperatingSystem.IsWindows()) WallpaperBrush.TryInstall();
            var vm = new MainViewModel(BobarPaths.FromEnvironment());
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            if (Program.RunArg(desktop.Args ?? []) is { } run) vm.SelectRun(run);
            // The picker's owner must be on screen first.
            if (Program.PickArg(desktop.Args ?? []) is { } pick) window.Opened += (_, _) => window.ShowPicker(vm.OpenPicker(pick));
            Program.ArgsReceived += args =>
            {
                if (Program.RunArg(args) is { } id) vm.SelectRun(id);
                window.BringToFront();
                if (Program.PickArg(args) is { } p) window.ShowPicker(vm.OpenPicker(p));
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
