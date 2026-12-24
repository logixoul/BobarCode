using System.Text.Json;
using Bobar.Core;
using Bobar.Core.Git;
using Bobar.Core.Loop;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;

namespace Bobar.Core.Tests;

/// <summary>A throwaway git repo with one commit.</summary>
public sealed class TempRepo : IDisposable
{
    public string Dir { get; }

    public TempRepo()
    {
        Dir = Path.Combine(Path.GetTempPath(), "bobar-test-repo-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Dir);
        Git("init", "-q", "-b", "main");
        Git("config", "user.name", "Test");
        Git("config", "user.email", "test@example.invalid");
        Git("config", "core.autocrlf", "false");
        Write("src/app.txt", "line 1\nline 2\n");
        Write(".gitignore", "*.log\n");
        Git("add", "-A");
        Git("commit", "-q", "-m", "initial");
    }

    public void Write(string rel, string text)
    {
        var p = Path.Combine(Dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    public string Git(params string[] args) => GitCli.RunAsync(Dir, args, CancellationToken.None).GetAwaiter().GetResult();

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Dir, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Temp config/data dirs, a repo with a change, and an engine wired to a FakeReviewer.</summary>
public sealed class TestEnv : IDisposable
{
    public TempRepo Repo { get; } = new();
    public string Root { get; }
    public BobarPaths Paths { get; }
    public FakeReviewer Fake { get; private set; }
    public List<TimeSpan> Delays { get; } = [];
    public List<string> GuiLaunches { get; } = [];
    /// <summary>Desktop notifications shown: (run id, title, text).</summary>
    public List<(string Run, string Title, string Text)> Notifications { get; } = [];
    public StringWriter Progress { get; } = new();
    public ReviewEngine Engine { get; private set; }

    /// <summary>Per-shorthand fakes for a discussion's participants (configured as fake reviewers); others get <see cref="Fake"/>.</summary>
    public Dictionary<string, FakeReviewer> Fakes { get; } = new();

    /// <param name="discussers">Shorthands added to the config as fake reviewers, each with its own FakeReviewer in <see cref="Fakes"/>.</param>
    public TestEnv(Dictionary<int, IEnumerable<FakeStep>>? script = null, int maxRounds = 5, double timeoutMinutes = 30, string? keys = null, string instructions = "", bool streams = false,
        IDictionary<string, Dictionary<int, IEnumerable<FakeStep>>?>? discussers = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "bobar-test-home-" + Guid.NewGuid().ToString("N")[..8]);
        Paths = new BobarPaths(Path.Combine(Root, "config"), Path.Combine(Root, "data"));
        var cfg = new ConfigFile
        {
            MaxRounds = maxRounds,
            ReviewerTimeoutMinutes = timeoutMinutes,
            ReviewerInstructions = instructions,
            Reviewers = new()
            {
                ["terra-old"] = new ReviewerEntry { Model = "openrouter/openai/gpt-6.1-terra", Effort = "medium", Hidden = true },
                ["sol"] = new ReviewerEntry { Model = "commandcode/gpt-6.2-sol", Effort = "medium" },
                ["ds"] = new ReviewerEntry { Model = "commandcode/deepseek/deepseek-v4.1-flash-fast", Effort = "high" },
                ["opus"] = new ReviewerEntry { Model = "claude-code/opus", Effort = "medium" },
            },
        };
        foreach (var (sh, steps) in discussers ?? new Dictionary<string, Dictionary<int, IEnumerable<FakeStep>>?>())
        {
            cfg.Reviewers[sh] = new ReviewerEntry { Model = "fake/fake" };
            Fakes[sh] = new FakeReviewer(steps);
        }
        Directory.CreateDirectory(Paths.ConfigDir);
        File.WriteAllText(Paths.ConfigFile, JsonSerializer.Serialize(cfg, BobarJson.Indented.ConfigFile));
        if (keys is not null) File.WriteAllText(Paths.KeysFile, keys);
        Repo.Write("src/app.txt", "line 1\nline 2 changed\n");
        Fake = new FakeReviewer(script, streams);
        Engine = MakeEngine();
    }

    /// <summary>What `pick` opening the GUI does: the test plays the GUI (e.g. writes the answer file). Null: nothing.</summary>
    public Action<string>? OnPick { get; set; }
    /// <summary>`pick`'s timeout for engines made after it's set.</summary>
    public TimeSpan PickTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Rewrites config.json after <paramref name="change"/>.</summary>
    public void EditConfig(Action<ConfigFile> change)
    {
        var cfg = JsonSerializer.Deserialize(File.ReadAllText(Paths.ConfigFile), BobarJson.Compact.ConfigFile)!;
        change(cfg);
        File.WriteAllText(Paths.ConfigFile, JsonSerializer.Serialize(cfg, BobarJson.Indented.ConfigFile));
    }

    public ReviewEngine MakeEngine() => new(new EngineOptions
    {
        OpenPicker = id => OnPick?.Invoke(id),
        PickTimeout = PickTimeout,
        Paths = Paths,
        ReviewerFactory = c => Fakes.TryGetValue(c.Shorthand, out var f) ? f : Fake,
        Delay = (t, ct) => { Delays.Add(t); return Task.CompletedTask; },
        Progress = Progress,
        LaunchGui = r => GuiLaunches.Add(r.RunId),
        Notify = (r, title, text) => Notifications.Add((r.RunId, title, text)),
        WaitPollInterval = TimeSpan.FromMilliseconds(20),
    });

    public Task<CommandResult> Start() => Engine.StartAsync("fake", "Changed line 2.", Repo.Dir, CancellationToken.None);

    public Task<CommandResult> Next(CommandResult prev, string json) => Engine.NextAsync(prev.RunId!, json, CancellationToken.None);

    public RunPaths Run(CommandResult r) => Paths.Run(r.RunId!);

    public void Dispose()
    {
        Repo.Dispose();
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class F
{
    public static object Finding(string severity = "bug", string title = "Something", string? previousId = null, params string[] refs)
        => previousId is null
            ? new { severity, title, explanation = "Because.", refs }
            : new { severity, title, explanation = "Still.", refs, previousId };

    public static FakeStep Out(params object[] findings) => FakeStep.Findings(findings);

    public static string Resp(params (string Id, string Action)[] items)
        => JsonSerializer.Serialize(new { responses = items.Select(i => new { id = i.Id, action = i.Action, reasoning = i.Action == "reject" ? "Not a problem: see Foo.cs:1." : "Fixed." }) });
}
