using Avalonia.VisualTree;
using System.Globalization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Bobar.App;
using Bobar.App.ViewModels;
using Bobar.App.Views;
using Bobar.Core;

namespace Bobar.Shots;

/// <summary>
/// Renders the main window offscreen (Avalonia headless + Skia) and saves PNGs, so a session without a screen can
/// check visual changes. The run is copied into a temp data dir first, so the real runs, trash and gui.json are never
/// touched; config.json and keys.env are read from the real config dir as usual.
///
///   dotnet run --project tools/Bobar.Shots -- --run &lt;id or prefix&gt; [--zoom 1.5,2] [--size 1280x820] [--expand] [--all] [--range 0-3] [--menu] [--pick single|multi] [--stats 0|1|2] [--theme light|dark] [--out dir]
///
/// One PNG per zoom level (default 1), named &lt;run&gt;@&lt;zoom&gt;.png. --expand opens every round, finding and hindsight
/// row first, and the last round's activity (a discussion's first turn); --all copies every run, not just that one, to fill the sidebar; --range picks the
/// sidebar's range (0 24 hours, 1 7 days, 2 30 days, 3 All time); --menu opens the hamburger menu and also saves it as
/// &lt;run&gt;-menu@&lt;zoom&gt;.png. Use a tall --size (e.g. 1280x3000) to capture a long body without scrolling.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        var run = Arg(args, "--run");
        if (run is null)
        {
            Console.Error.WriteLine("usage: bobar-shots --run <id or prefix> [--zoom 1,1.5] [--size 1280x820] [--expand] [--all] [--range 0-3] [--menu] [--pick single|multi] [--theme light|dark] [--out dir]");
            return 2;
        }
        var zooms = (Arg(args, "--zoom") ?? "1").Split(',').Select(z => double.Parse(z, CultureInfo.InvariantCulture)).ToList();
        var size = (Arg(args, "--size") ?? "1280x820").Split('x').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var outDir = Path.GetFullPath(Arg(args, "--out") ?? Path.Combine(Path.GetTempPath(), "bobar-shots"));
        var expand = args.Contains("--expand");

        // Copy the run into a throwaway data dir.
        var real = BobarPaths.FromEnvironment();
        var source = Directory.Exists(real.RunsDir)
            ? Directory.GetDirectories(real.RunsDir).Select(Path.GetFileName).OfType<string>()
                .Where(d => d.StartsWith(run, StringComparison.OrdinalIgnoreCase)).Order().LastOrDefault()
            : null;
        if (source is null)
        {
            Console.Error.WriteLine($"No run matching '{run}' in {real.RunsDir}.");
            return 1;
        }
        var data = Path.Combine(Path.GetTempPath(), "bobar-shots-data", Guid.NewGuid().ToString("N")[..8]);
        // --all copies every run too, so the sidebar looks like the real one (still selecting --run).
        foreach (var dir in args.Contains("--all") ? Directory.GetDirectories(real.RunsDir).Select(Path.GetFileName).OfType<string>() : [source])
            CopyDir(Path.Combine(real.RunsDir, dir), Path.Combine(data, "runs", dir));
        var paths = new BobarPaths(real.ConfigDir, data);

        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

        Directory.CreateDirectory(outDir);
        try
        {
            var vm = new MainViewModel(paths);
            if (Arg(args, "--range") is { } range) vm.RangeIndex = int.Parse(range, CultureInfo.InvariantCulture);
            vm.SelectRun(source);
            vm.Refresh();
            var window = new MainWindow { DataContext = vm, Width = size[0], Height = size[1] };
            if (Arg(args, "--theme") is { } theme)
                window.RequestedThemeVariant = theme.Equals("dark", StringComparison.OrdinalIgnoreCase) ? ThemeVariant.Dark : ThemeVariant.Light;
            window.Show();
            Settle();
            if (expand)
            {
                Expand(vm);
                Settle();
                // View-only expanders (e.g. a discussion's question) have no view-model flag.
                foreach (var x in window.GetVisualDescendants().OfType<Avalonia.Controls.Expander>()) x.IsExpanded = true;
                Settle();
            }
            foreach (var z in zooms)
            {
                vm.Zoom = z;
                Settle();
                var stem = $"{source}{(Arg(args, "--theme") is { } t ? "-" + t : "")}";
                var at = $"@{z.ToString(CultureInfo.InvariantCulture)}.png";
                var file = Path.Combine(outDir, stem + at);
                if (window.CaptureRenderedFrame() is not { } frame)
                {
                    Console.Error.WriteLine("Nothing was rendered.");
                    return 1;
                }
                frame.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                Console.WriteLine(file);
                if (!args.Contains("--menu")) continue;
                if (window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Name == "MenuButton") is not { Flyout: Avalonia.Controls.Primitives.PopupFlyoutBase menu } button)
                {
                    Console.Error.WriteLine("No menu button with a flyout to open.");
                    return 1;
                }
                menu.ShowAt(button);
                Settle();
                // The flyout may be its own top level or sit in the window's overlay layer: capture whichever holds it.
                var popup = (menu as Avalonia.Controls.MenuFlyout)?.Items.OfType<Avalonia.Visual>().FirstOrDefault() is { } item
                    ? Avalonia.Controls.TopLevel.GetTopLevel(item) : null;
                if (popup?.CaptureRenderedFrame() is not { } menuFrame)
                {
                    Console.Error.WriteLine("The menu did not render.");
                    return 1;
                }
                var menuFile = Path.Combine(outDir, stem + "-menu" + at);
                menuFrame.Save(menuFile, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                Console.WriteLine(menuFile);
                menu.Hide();
                Settle();
            }
            if (Arg(args, "--stats") is { } tab)
            {
                var statsFile = Path.Combine(outDir, $"{source}-stats-{tab}.png");
                if (!ShotStats(window, paths, int.Parse(tab, CultureInfo.InvariantCulture), size, statsFile))
                {
                    Console.Error.WriteLine("The Model stats window did not render.");
                    return 1;
                }
                Console.WriteLine(statsFile);
            }
            if (Arg(args, "--pick") is { } pickMode)
            {
                var pickFile = Path.Combine(outDir, $"{source}-pick-{pickMode}.png");
                if (!ShotPicker(window, vm, paths, pickMode, pickFile))
                {
                    Console.Error.WriteLine("The picker did not render.");
                    return 1;
                }
                Console.WriteLine(pickFile);
            }
            window.Close();
            vm.Dispose();
        }
        finally
        {
            try { Directory.Delete(data, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return 0;
    }

    /// <summary>--pick single|multi: the reviewer picker over the window, as `bobar-cli pick` opens it, saved as &lt;run&gt;-pick-&lt;mode&gt;.png.</summary>
    private static bool ShotPicker(MainWindow window, MainViewModel vm, BobarPaths paths, string mode, string file)
    {
        const string id = "shots";
        Bobar.Core.IO.RunFiles.WriteJson(paths.PickRequestFile(id), new Bobar.Core.Model.PickRequest { Purpose = "breview", Multi = mode == "multi" },
            Bobar.Core.Model.BobarJson.Indented.PickRequest, Bobar.Core.Redactor.None);
        if (vm.OpenPicker(id) is not { } picker) return false;
        if (picker.Multi) foreach (var r in picker.Rows.Take(2)) r.IsPicked = true;
        var w = new PickerWindow { DataContext = picker, RequestedThemeVariant = window.RequestedThemeVariant };
        w.Show(window);
        Settle();
        if (w.CaptureRenderedFrame() is not { } frame) return false;
        frame.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        File.Delete(paths.PickRequestFile(id)); // closes without answering
        w.Close();
        return true;
    }

    /// <summary>--stats 0|1|2: the Model stats window on that tab (Reviewers, Leaderboard, Notes) over the copied runs (use --all), saved as &lt;run&gt;-stats-&lt;tab&gt;.png.</summary>
    private static bool ShotStats(MainWindow window, BobarPaths paths, int tab, int[] size, string file)
    {
        var runs = Bobar.Core.Runs.RunReader.ListRuns(paths).Select(p => (p, Bobar.Core.Runs.RunReader.LoadState(p))).ToList();
        var w = new ReviewersWindow
        {
            DataContext = new ReviewersViewModel(runs, _ => null, (_, _) => { }),
            RequestedThemeVariant = window.RequestedThemeVariant,
            Width = size[0],
            Height = size[1],
        };
        w.Show(window);
        Settle();
        w.GetVisualDescendants().OfType<Avalonia.Controls.TabControl>().First().SelectedIndex = tab;
        Settle();
        if (w.CaptureRenderedFrame() is not { } frame) return false;
        frame.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        w.Close();
        return true;
    }

    /// <summary>Lets bindings, layout and rendering catch up.</summary>
    private static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Expand(MainViewModel vm)
    {
        if (vm.Detail is not { } d) return;
        foreach (var round in d.Table.Rounds)
        {
            round.IsExpanded = round.CanExpand;
            foreach (var f in round.Findings) f.IsExpanded = f.CanExpand;
        }
        foreach (var row in d.Hindsight.AcceptedWrongly.Concat(d.Hindsight.RejectedWrongly)) row.IsExpanded = row.CanExpand;
        // A review: open the last round's activity.
        if (d.Discuss is null && d.Table.Rounds.LastOrDefault() is { } last) last.ToggleActivityCommand.Execute(null);
        // A discussion: open the first turn on its activity.
        if (d.Discuss is { } disc && disc.Rows.SelectMany(r => r.Cells).FirstOrDefault(c => c.CanOpen) is { } cell)
        {
            disc.Open(cell);
            disc.ShowActivityViewCommand.Execute(null);
        }
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
