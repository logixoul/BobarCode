using System.Diagnostics;
using Bobar.Core;
using Bobar.Core.Proc;

namespace Bobar.Cli;

/// <summary>
/// A desktop notification (Windows toast, macOS banner), e.g. when the author asks the user about findings. Best
/// effort: the CLI needs no GUI open for it. On Windows it is shown through Windows PowerShell's WinRT access (no extra
/// dependency), as "BobarCode" when install.ps1 has registered that app id, else as Windows PowerShell; a click opens
/// BobarCode on the run when install.ps1 has registered the bobar: scheme. Text reaches the script through environment
/// variables, never through its source.
/// </summary>
internal static class Toast
{
    /// <summary>The app id install.ps1 registers (HKCU\Software\Classes\AppUserModelId\BobarCode).</summary>
    public const string AppId = "BobarCode";
    /// <summary>Windows PowerShell's own app id: the fallback, so a toast still shows before install.ps1 registered ours.</summary>
    private const string PowerShellAppId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private const string Script = """
        $ErrorActionPreference = 'Stop'
        $null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
        $t = [Security.SecurityElement]::Escape($env:BOBAR_TOAST_TITLE)
        $b = [Security.SecurityElement]::Escape($env:BOBAR_TOAST_TEXT)
        $launch = ''
        if ($env:BOBAR_TOAST_LAUNCH) { $launch = ' activationType="protocol" launch="' + [Security.SecurityElement]::Escape($env:BOBAR_TOAST_LAUNCH) + '"' }
        $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
        $xml.LoadXml("<toast$launch><visual><binding template=`"ToastGeneric`"><text>$t</text><text>$b</text></binding></visual></toast>")
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($env:BOBAR_TOAST_APPID).Show([Windows.UI.Notifications.ToastNotification]::new($xml))
        """;

    public static void Show(RunPaths run, string title, string text)
    {
        if (OperatingSystem.IsWindows()) ShowWindows(run, title, text);
        else if (OperatingSystem.IsMacOS()) ShowMac(title, text);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ShowWindows(RunPaths run, string title, string text)
    {
        static bool Registered(string key)
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);
            return k is not null;
        }
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "-" }) psi.ArgumentList.Add(a);
        psi.Environment["BOBAR_TOAST_APPID"] = Registered(@"Software\Classes\AppUserModelId\" + AppId) ? AppId : PowerShellAppId;
        psi.Environment["BOBAR_TOAST_TITLE"] = title;
        psi.Environment["BOBAR_TOAST_TEXT"] = text;
        psi.Environment["BOBAR_TOAST_LAUNCH"] = Registered(@"Software\Classes\bobar") ? "bobar:run/" + Uri.EscapeDataString(run.RunId) : "";
        Run(psi, Script);
    }

    private static void ShowMac(string title, string text)
    {
        var psi = new ProcessStartInfo("osascript") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-e", "on run argv", "-e", "display notification (item 2 of argv) with title (item 1 of argv)", "-e", "end run", title, text })
            psi.ArgumentList.Add(a);
        Run(psi, null);
    }

    private static void Run(ProcessStartInfo psi, string? stdin)
    {
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"could not start {psi.FileName}");
        p.StandardInput.Write(stdin ?? "");
        p.StandardInput.Close();
        var err = p.StandardError.ReadToEndAsync();
        _ = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(Patience))
        {
            ProcessRunner.KillTree(p);
            throw new InvalidOperationException($"{psi.FileName} did not finish within {Patience.TotalSeconds:0} s");
        }
        if (p.ExitCode != 0) throw new InvalidOperationException($"{psi.FileName} failed: {err.Result.Trim()}");
    }
}
