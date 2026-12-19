using System.Text.Json;
using Bobar.Core.IO;
using Bobar.Core.Loop;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;
using Bobar.Core.Runs;
using static Bobar.Core.Tests.F;

namespace Bobar.Core.Tests;

/// <summary>Reviewer specs with an effort (`sol@high`), hidden reviewers and `pick` (the GUI's reviewer picker over files).</summary>
public class PickTests
{
    private static Dictionary<int, IEnumerable<FakeStep>> Clean => new() { [1] = [Out()] };

    /// <summary>A Pi reviewer "pi1" offering low and high (configured at low); the FakeReviewer still does the reviewing.</summary>
    private static TestEnv EnvWithPi()
    {
        var env = new TestEnv(Clean);
        env.EditConfig(c => c.Reviewers["pi1"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "p", Model = "m", Thinking = "low", Efforts = ["low", "high"] });
        return env;
    }

    /// <summary>Plays the GUI: answers each pick request with <paramref name="answer"/>, checking the request first.</summary>
    private static void Answer(TestEnv env, PickAnswer answer, Action<PickRequest>? check = null) => env.OnPick = id =>
    {
        var req = RunFiles.ReadJson(env.Paths.PickRequestFile(id), BobarJson.Compact.PickRequest)!;
        check?.Invoke(req);
        RunFiles.WriteJson(env.Paths.PickAnswerFile(id), answer, BobarJson.Indented.PickAnswer, Redactor.None);
    };

    [Fact]
    public async Task Effort_in_the_spec_overrides_the_configured_one()
    {
        using var env = EnvWithPi();
        var r = await env.Engine.StartAsync("pi1@high", "Changed line 2.", env.Repo.Dir, CancellationToken.None);
        Assert.Equal("done", r.Status);
        var started = RunReader.LoadState(env.Run(r)).Started!;
        Assert.Equal("pi1", started.Reviewer);
        Assert.Equal("high", started.ReviewerConfig.Thinking);
        Assert.Equal("low", ConfigStore.Load(env.Paths).Reviewers["pi1"].Thinking); // the config is untouched
    }

    [Fact]
    public async Task Without_an_effort_the_configured_one_applies()
    {
        using var env = EnvWithPi();
        var r = await env.Engine.StartAsync("pi1", "Changed line 2.", env.Repo.Dir, CancellationToken.None);
        Assert.Equal("low", RunReader.LoadState(env.Run(r)).Started!.ReviewerConfig.Thinking);
    }

    [Fact]
    public async Task An_effort_the_reviewer_does_not_offer_is_refused()
    {
        using var env = EnvWithPi();
        var r = await env.Engine.StartAsync("pi1@max", "Changed line 2.", env.Repo.Dir, CancellationToken.None);
        Assert.Equal("error", r.Status);
        Assert.Contains("has no effort 'max'. It offers: low, high.", r.Body);
        Assert.Null(r.RunId);
    }

    [Fact]
    public async Task Claude_effort_lands_in_Effort()
    {
        using var env = new TestEnv(Clean);
        var r = await env.Engine.StartAsync("opus@xhigh", "Changed line 2.", env.Repo.Dir, CancellationToken.None);
        var cfg = RunReader.LoadState(env.Run(r)).Started!.ReviewerConfig;
        Assert.Equal("xhigh", cfg.Effort);
        Assert.Equal("opus @ xhigh", cfg.ModelWithEffort);
    }

    [Fact]
    public async Task Without_an_efforts_list_every_level_of_the_kind_is_offered()
    {
        using var env = new TestEnv(Clean);
        Assert.Null(ConfigStore.Load(env.Paths).Reviewers["terra-old"].Efforts); // from Pi's catalog, not models.json
        var r = await env.Engine.StartAsync("terra-old@minimal", "Changed line 2.", env.Repo.Dir, CancellationToken.None);
        Assert.Equal("minimal", RunReader.LoadState(env.Run(r)).Started!.ReviewerConfig.Thinking);
    }

    [Fact]
    public async Task Discussion_models_take_efforts_and_keep_their_shorthands()
    {
        using var env = new TestEnv(discussers: new Dictionary<string, Dictionary<int, IEnumerable<FakeStep>>?> { ["a"] = null });
        var r = await env.Engine.DiscussStartAsync(["a", "opus@max"], "Which?", "q", null, 2, CancellationToken.None);
        var started = RunReader.LoadState(env.Run(r)).Started!;
        Assert.Equal(["a", "opus"], started.Discussers.Select(d => d.Shorthand));
        Assert.Equal("max", started.Discussers[1].Config.Effort);
        var dup = await env.Engine.DiscussStartAsync(["opus@low", "opus@max"], "Which?", "q", null, 2, CancellationToken.None);
        Assert.Contains("'opus' is listed more than once", dup.Body);
    }

    [Fact]
    public void Config_rejects_unknown_efforts_and_at_signs()
    {
        static string Error(string reviewers)
            => Assert.Throws<ConfigException>(() => ConfigStore.Parse($"{{ \"reviewers\": {{ {reviewers} }} }}", "config.json")).Message;
        Assert.Contains("lists effort 'off', which a claude reviewer doesn't have", Error("\"o\": { \"kind\": \"claude\", \"model\": \"opus\", \"efforts\": [\"off\", \"low\"] }"));
        Assert.Contains("'@' is reserved", Error("\"a@b\": { \"kind\": \"claude\", \"model\": \"opus\" }"));
    }

    [Fact]
    public void Default_config_hides_the_old_reviewers_and_writes_hidden_only_when_set()
    {
        var cfg = AppConfig.CreateDefault();
        Assert.All(cfg.Reviewers.Where(r => r.Key.EndsWith("-old")), r => Assert.True(r.Value.Hidden));
        Assert.All(cfg.Reviewers.Where(r => !r.Key.EndsWith("-old")), r => Assert.False(r.Value.Hidden));
        var json = JsonSerializer.Serialize(cfg, BobarJson.Indented.AppConfig);
        Assert.Equal(cfg.Reviewers.Count(r => r.Value.Hidden), json.Split("\"hidden\": true").Length - 1);
        Assert.DoesNotContain("\"hidden\": false", json);
        // Every default efforts list is valid for its kind (Parse validates).
        ConfigStore.Parse(json, "config.json");
    }

    [Fact]
    public void Default_efforts_match_the_bundled_thinking_maps()
    {
        // Pi clamps a level its model's thinkingLevelMap doesn't map, so a declared model's efforts must be exactly the mapped ones.
        var maps = new Dictionary<string, List<string>>();
        using var doc = JsonDocument.Parse(PiReviewer.Models);
        foreach (var prov in doc.RootElement.GetProperty("providers").EnumerateObject())
            foreach (var m in prov.Value.GetProperty("models").EnumerateArray())
                if (m.TryGetProperty("thinkingLevelMap", out var map))
                    maps[$"{prov.Name}/{m.GetProperty("id").GetString()}"] = map.EnumerateObject().Where(l => l.Value.ValueKind == JsonValueKind.String).Select(l => l.Name).ToList();
        var checkedCount = 0;
        foreach (var (name, r) in AppConfig.CreateDefault().Reviewers.Where(r => r.Value.Kind == ReviewerKinds.Pi))
        {
            if (!maps.TryGetValue($"{r.Provider}/{r.Model}", out var mapped)) continue; // from Pi's own catalog
            Assert.True(r.Efforts is not null, $"{name} needs an efforts list");
            Assert.Equal(mapped, r.Efforts);
            checkedCount++;
        }
        Assert.True(checkedCount >= 15);
    }

    // ───────────────────────────── pick ─────────────────────────────

    [Fact]
    public async Task Pick_returns_the_GUIs_answer_and_cleans_up()
    {
        using var env = EnvWithPi();
        PickRequest? seen = null;
        Answer(env, new PickAnswer { Picks = ["pi1@high"] }, req => seen = req);
        var r = await env.Engine.PickAsync("breview", multi: false, CancellationToken.None);
        Assert.Equal("picked", r.Status);
        Assert.StartsWith("STATUS: picked\n\nPICKED: pi1@high\n", r.Render());
        Assert.Contains("--reviewer pi1@high", r.Body);
        Assert.Equal("breview", seen!.Purpose);
        Assert.False(seen.Multi);
        Assert.Empty(Directory.EnumerateFiles(env.Paths.PicksDir));
    }

    [Fact]
    public async Task Pick_multi_returns_models()
    {
        using var env = EnvWithPi();
        Answer(env, new PickAnswer { Picks = ["pi1@low", "opus@max"] }, req => Assert.True(req.Multi));
        var r = await env.Engine.PickAsync("bdiscuss", multi: true, CancellationToken.None);
        Assert.Equal("picked", r.Status);
        Assert.Contains("PICKED: pi1@low,opus@max", r.Body);
        Assert.Contains("--models pi1@low,opus@max", r.Body);
    }

    [Fact]
    public async Task Pick_cancelled_in_the_GUI()
    {
        using var env = new TestEnv(Clean);
        Answer(env, new PickAnswer { Cancelled = true });
        var r = await env.Engine.PickAsync("breview", multi: false, CancellationToken.None);
        Assert.Equal("cancelled", r.Status);
        Assert.Equal(1, r.ExitCode);
        Assert.Contains("Run nothing else", r.Body);
    }

    [Fact]
    public async Task Pick_refuses_an_answer_that_does_not_resolve()
    {
        using var env = EnvWithPi();
        Answer(env, new PickAnswer { Picks = ["pi1@max"] });
        var r = await env.Engine.PickAsync("breview", multi: false, CancellationToken.None);
        Assert.Equal("error", r.Status);
        Assert.Contains("has no effort 'max'", r.Body);

        Answer(env, new PickAnswer { Picks = ["pi1"] });
        r = await env.Engine.PickAsync("bdiscuss", multi: true, CancellationToken.None);
        Assert.Contains("at least two models", r.Body);
    }

    [Fact]
    public async Task Pick_times_out_and_withdraws_its_request()
    {
        using var env = new TestEnv(Clean) { PickTimeout = TimeSpan.FromMilliseconds(100) };
        string? id = null;
        env.OnPick = x => id = x;
        var r = await env.MakeEngine().PickAsync("breview", multi: false, CancellationToken.None);
        Assert.Equal("error", r.Status);
        Assert.Contains("Nobody picked in BobarCode", r.Body);
        Assert.False(File.Exists(env.Paths.PickRequestFile(id!)));
    }

    [Fact]
    public async Task Pick_records_its_deadline_and_sweeps_stale_files()
    {
        using var env = new TestEnv(Clean);
        Directory.CreateDirectory(env.Paths.PicksDir);
        var stale = env.Paths.PickRequestFile("old");
        File.WriteAllText(stale, "{}");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));
        PickRequest? seen = null;
        Answer(env, new PickAnswer { Cancelled = true }, req => seen = req);
        await env.Engine.PickAsync("breview", multi: false, CancellationToken.None);
        Assert.False(File.Exists(stale));
        Assert.InRange(seen!.Until - seen.T, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(11));
    }

    [Fact]
    public async Task Pick_needs_enough_reviewers_that_are_not_hidden()
    {
        using var env = new TestEnv(Clean);
        env.EditConfig(c =>
        {
            foreach (var r in c.Reviewers.Values) r.Hidden = true;
            c.Reviewers["opus"].Hidden = false;
        });
        var r = await env.Engine.PickAsync("bdiscuss", multi: true, CancellationToken.None);
        Assert.Contains("has 1 reviewer that isn't hidden; the picker needs two", r.Body);
    }

    [Fact]
    public async Task Pick_rejects_a_bad_purpose()
    {
        using var env = new TestEnv(Clean);
        var r = await env.Engine.PickAsync("../x", multi: false, CancellationToken.None);
        Assert.Contains("--for '../x' must be", r.Body);
    }
}
