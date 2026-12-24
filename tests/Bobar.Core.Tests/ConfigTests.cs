using System.Text.Json.Nodes;
using Bobar.Core.Model;
using Bobar.Core.Reviewers;

namespace Bobar.Core.Tests;

/// <summary>config.json: merging over the built-in providers, resolving reviewers, Pi's models.json, and old files.</summary>
public class ConfigTests
{
    private static AppConfig Parse(string json) => ConfigStore.Parse(json, "config.json");
    private static string Error(string json) => Assert.Throws<ConfigException>(() => Parse(json)).Message;
    private static JsonObject PiProvider(AppConfig cfg, string name) => (JsonObject)JsonNode.Parse(PiModels.Json(cfg.Providers))!["providers"]![name]!;

    private const string Acme = """
        "acme": {
          "api": "openai-completions", "baseUrl": "https://api.acme.ai/v1", "key": "ACME_API_KEY", "quirks": { "sessionHeader": true },
          "models": { "acme/large": { "context": 1000, "maxOutput": 100, "images": true, "efforts": { "off": "none", "high": "hard" },
                                      "price": { "input": 1, "output": 5 }, "tierPrices": { "flex": { "input": 0.5, "output": 2 } } } }
        }
        """;

    private sealed class TempConfig : IDisposable
    {
        public BobarPaths Paths { get; }
        public TempConfig(string? text = null)
        {
            var dir = Path.Combine(Path.GetTempPath(), "bobar-cfg-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            Paths = new BobarPaths(dir, dir);
            if (text is not null) Text = text;
        }
        public string Text { get => File.ReadAllText(Paths.ConfigFile); set => File.WriteAllText(Paths.ConfigFile, value); }
        public string[] Files => [.. Directory.GetFiles(Paths.ConfigDir).Select(f => Path.GetFileName(f)).Order()];
        public void Dispose() => Directory.Delete(Paths.ConfigDir, true);
    }

    [Fact]
    public void The_default_file_is_written_and_loads()
    {
        using var t = new TempConfig();
        var cfg = ConfigStore.Load(t.Paths);
        Assert.Equal(ConfigStore.DefaultText, t.Text);
        Assert.Equal(["opus", "ds", "sol", "glm"], cfg.Reviewers.Keys);
        Assert.All(cfg.Reviewers.Values.Where(r => r.Kind == ReviewerKinds.Pi), r => Assert.True(cfg.Prices.ContainsKey(r.PriceKey), r.PriceKey));
        Assert.Equal(["config.json"], t.Files);
    }

    [Fact]
    public void The_smoke_config_loads_with_a_price_for_every_model()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "scripts", "smoke-config.json"))) dir = Path.GetDirectoryName(dir)!;
        var cfg = Parse(File.ReadAllText(Path.Combine(dir, "scripts", "smoke-config.json")));
        Assert.True(cfg.Reviewers.Count >= 20);
        Assert.All(cfg.Reviewers.Values.Where(r => r.Kind == ReviewerKinds.Pi), r => Assert.True(cfg.Prices.ContainsKey(r.PriceKey), r.PriceKey));
    }

    [Fact]
    public void A_reviewer_resolves_to_its_providers_settings()
    {
        var cfg = Parse($$"""{ "providers": { {{Acme}} }, "reviewers": { "a": { "model": "acme/acme/large", "serviceTier": "flex" }, "o": { "model": "claude-code/opus" }, "g": { "model": "groq/some-model" } } }""");
        var a = cfg.Reviewers["a"];
        Assert.Equal((ReviewerKinds.Pi, "acme", "acme/large"), (a.Kind, a.Provider, a.Model));
        Assert.Equal(["ACME_API_KEY"], a.Env);
        Assert.Equal(["off", "high"], a.Efforts!);
        Assert.Equal("high", a.Thinking); // no medium
        Assert.Equal(0.5, cfg.Prices[a.PriceKey].Input);
        Assert.Equal((ReviewerKinds.Claude, "opus", "medium", "anthropic/opus @ medium"), (cfg.Reviewers["o"].Kind, cfg.Reviewers["o"].Model, cfg.Reviewers["o"].Effort, cfg.Reviewers["o"].Identity));
        // A model of a provider Pi knows needs no declaration.
        Assert.Equal(("groq", "some-model"), (cfg.Reviewers["g"].Provider, cfg.Reviewers["g"].Model));
        Assert.Equal(["GROQ_API_KEY"], cfg.Reviewers["g"].Env);
    }

    [Fact]
    public void User_providers_merge_over_the_built_in_ones()
    {
        var cfg = Parse("""{ "providers": { "commandcode": { "models": { "gpt-6.2-sol": { "price": { "input": 3 }, "efforts": ["low"] }, "tencent/hy4": null } }, "lithos": null } }""");
        var sol = cfg.Providers["commandcode"].Models!["gpt-6.2-sol"];
        Assert.Equal((3, 10), (sol.Price!.Input, sol.Price.Output));
        Assert.Equal(["low"], ConfigResolver.Efforts(sol)!.Select(e => e.Level));
        Assert.Equal(1050000, sol.Context);
        Assert.False(cfg.Prices.ContainsKey("commandcode/tencent/hy4"));
        Assert.False(cfg.Providers.ContainsKey("lithos"));
        Assert.True(ConfigResolver.BuiltIn.ContainsKey("lithos"));
    }

    [Fact]
    public void Mistakes_get_a_clear_error()
    {
        static string R(string reviewer, string providers = "") => Error($$"""{ "providers": { {{providers}} }, "reviewers": { "x": { {{reviewer}} } } }""");
        Assert.Contains("needs a model as \"provider/model\"", R("\"model\": \"opus\""));
        Assert.Contains("no provider 'nope'", R("\"model\": \"nope/m\""));
        Assert.Contains("has no model 'gpt-9'", R("\"model\": \"commandcode/gpt-9\""));
        Assert.Contains("has no effort 'max'. It offers: low, medium, high, xhigh", R("\"model\": \"commandcode/gpt-6.2-sol\", \"effort\": \"max\""));
        Assert.Contains("has no effort 'off'", R("\"model\": \"claude-code/opus\", \"effort\": \"off\""));
        Assert.Contains("thinking", R("\"model\": \"claude-code/opus\", \"thinkingg\": \"high\""));
        Assert.Contains("needs a baseUrl", R("\"model\": \"p/m\"", "\"p\": { \"api\": \"openai-completions\" }"));
        Assert.Contains("needs an api", R("\"model\": \"p/m\"", "\"p\": { \"baseUrl\": \"http://x\" }"));
        Assert.Contains("unknown api 'soap'", R("\"model\": \"p/m\"", "\"p\": { \"api\": \"soap\" }"));
        Assert.Contains("unknown effort 'huge'", R("\"model\": \"openai/m\"", "\"openai\": { \"models\": { \"m\": { \"efforts\": [\"huge\"] } } }"));
        Assert.Contains("extraBody only works", R("\"model\": \"google/m\"", "\"google\": { \"models\": { \"m\": { \"extraBody\": { \"a\": 1 } } } }"));
        Assert.Contains("'@' is reserved", Error("""{ "reviewers": { "a@b": { "model": "claude-code/opus" } } }"""));
        // A key pasted in the wrong place isn't echoed.
        var pasted = R("\"model\": \"openai/m\"", "\"openai\": { \"key\": \"sk-secret123\" }");
        Assert.Contains("not the keys themselves", pasted);
        Assert.DoesNotContain("secret123", pasted);
    }

    [Fact]
    public void Pi_gets_a_custom_provider()
    {
        var p = PiProvider(Parse($$"""{ "providers": { {{Acme}} } }"""), "acme");
        Assert.Equal("https://api.acme.ai/v1", p["baseUrl"]!.GetValue<string>());
        Assert.Equal("$ACME_API_KEY", p["apiKey"]!.GetValue<string>());
        Assert.True(p["compat"]!["sendSessionAffinityHeaders"]!.GetValue<bool>());
        Assert.False(p["compat"]!["supportsStore"]!.GetValue<bool>());
        var m = p["models"]![0]!;
        Assert.Equal("acme/large", m["id"]!.GetValue<string>());
        Assert.Equal("""{"off":"none","minimal":null,"low":null,"medium":null,"high":"hard","xhigh":null,"max":null}""", m["thinkingLevelMap"]!.ToJsonString());
        Assert.Equal("""["text","image"]""", m["input"]!.ToJsonString());
    }

    [Fact]
    public void Pi_gets_only_differences_for_a_provider_it_knows()
    {
        var cfg = Parse("""
            { "providers": { "openai": { "key": "MY_KEY", "models": {
                "listed": { "efforts": ["low"], "price": { "input": 1, "output": 1 } },
                "mapped": { "efforts": { "low": "tiny" }, "pi": { "maxTokens": 5 } } } },
              "local": { "api": "openai-completions", "baseUrl": "http://localhost:1/v1", "models": { "m": { "efforts": [] } } } } }
            """);
        var p = PiProvider(cfg, "openai");
        Assert.Equal("$MY_KEY", p["apiKey"]!.GetValue<string>());
        Assert.Null(p["models"]);
        Assert.Null(p["compat"]);
        var overrides = (JsonObject)p["modelOverrides"]!;
        Assert.Equal(["mapped"], overrides.Select(o => o.Key)); // a list and a price are ours alone
        Assert.Equal("tiny", overrides["mapped"]!["thinkingLevelMap"]!["low"]!.GetValue<string>());
        Assert.Equal(5, overrides["mapped"]!["maxTokens"]!.GetValue<int>());
        var local = PiProvider(cfg, "local");
        Assert.Equal("none", local["apiKey"]!.GetValue<string>());
        Assert.False(local["models"]![0]!["reasoning"]!.GetValue<bool>());
    }

    [Fact]
    public void Saving_instructions_keeps_the_rest_of_the_file()
    {
        using var t = new TempConfig();
        ConfigStore.SaveReviewerInstructions(t.Paths, "  Prefer \"lightweight\" designs.\nLine two – ок.\n");
        Assert.Equal("Prefer \"lightweight\" designs.\nLine two – ок.", ConfigStore.Load(t.Paths).ReviewerInstructions);
        Assert.Equal(ConfigStore.DefaultText.Split('\n').Length, t.Text.Split('\n').Length);
        Assert.Contains("// A reviewer is your name for a model at an effort.", t.Text);
        ConfigStore.SaveReviewerInstructions(t.Paths, "");
        Assert.Equal(ConfigStore.DefaultText, t.Text);

        t.Text = "// mine\n{ \"maxRounds\": 3 }";
        ConfigStore.SaveReviewerInstructions(t.Paths, "x");
        Assert.Equal((3, "x"), (ConfigStore.Load(t.Paths).MaxRounds, ConfigStore.Load(t.Paths).ReviewerInstructions));
        Assert.StartsWith("// mine\n", t.Text);
        t.Text = "{}";
        ConfigStore.SaveReviewerInstructions(t.Paths, "x");
        Assert.Equal("x", ConfigStore.Load(t.Paths).ReviewerInstructions);

        t.Text = "{ broken";
        Assert.Throws<ConfigException>(() => ConfigStore.SaveReviewerInstructions(t.Paths, "x"));
        Assert.Equal("{ broken", t.Text);
    }

    private const string Old = """
        {
          "maxRounds": 4,
          "reviewerInstructions": "Keep it light.",
          "reviewers": {
            "ds": { "incremental": true, "kind": "pi", "provider": "commandcode", "model": "deepseek/deepseek-v4.1-flash-fast", "thinking": "high", "env": ["COMMAND_CODE_API_KEY"], "efforts": ["low", "high", "max"] },
            "ergo": { "kind": "pi", "provider": "commandcode", "model": "amazon/ergo-1.0", "thinking": "medium", "env": ["COMMAND_CODE_API_KEY"], "hidden": true },
            "q": { "kind": "pi", "provider": "openrouter", "model": "qwen/qwen4-35b-a3b", "thinking": "low", "env": ["OPENROUTER_API_KEY"], "efforts": ["low", "high"] },
            "flex": { "kind": "pi", "provider": "openai", "model": "gpt-6.2-sol", "thinking": "medium", "env": ["MY_OPENAI_KEY"], "serviceTier": "flex" },
            "opus": { "kind": "claude", "model": "opus", "effort": "medium", "env": [], "efforts": ["low", "medium", "high", "xhigh", "max"] }
          },
          "prices": {
            "commandcode/deepseek/deepseek-v4.1-flash-fast": { "input": 0.32, "output": 1.16, "cacheRead": 0.032 },
            "commandcode/amazon/ergo-1.0": { "input": 9, "output": 3 },
            "openrouter/qwen/qwen4-35b-a3b": { "input": 0.06, "output": 0.36, "cacheRead": 0.003 },
            "openai/gpt-6.2-sol@flex": { "input": 1, "output": 5 },
            "unused/m": { "input": 1, "output": 1 }
          },
          "webSearch": { "env": "BRAVE_API_KEY", "pricePerCall": 0.005 }
        }
        """;

    [Fact]
    public void An_old_file_is_converted_with_a_backup_and_only_differences_kept()
    {
        using var t = new TempConfig(Old);
        var cfg = ConfigStore.Load(t.Paths);
        Assert.Equal(["config.json", "config.old-format.json"], t.Files);
        Assert.Equal(Old, File.ReadAllText(Path.Combine(t.Paths.ConfigDir, "config.old-format.json")));
        var json = JsonNode.Parse(t.Text)!;
        Assert.Null(json["prices"]);
        Assert.Equal("""{"model":"commandcode/deepseek/deepseek-v4.1-flash-fast","effort":"high","incremental":true}""", json["reviewers"]!["ds"]!.ToJsonString());
        Assert.Equal("""{"model":"claude-code/opus","effort":"medium"}""", json["reviewers"]!["opus"]!.ToJsonString());
        Assert.Equal("""
            {"openrouter":{"models":{"qwen/qwen4-35b-a3b":{"efforts":["low","high"],"price":{"input":0.06,"output":0.36,"cacheRead":0.003}}}},"openai":{"key":"MY_OPENAI_KEY","models":{"gpt-6.2-sol":{"tierPrices":{"flex":{"input":1,"output":5}}}}},"commandcode":{"models":{"amazon/ergo-1.0":{"price":{"input":9,"output":3}}}},"unused":{"models":{"m":{"price":{"input":1,"output":1}}}}}
            """, json["providers"]!.ToJsonString());
        Assert.Equal(4, cfg.MaxRounds);
        Assert.Equal("Keep it light.", cfg.ReviewerInstructions);
        Assert.Equal(["MY_OPENAI_KEY"], cfg.Reviewers["flex"].Env);
        Assert.Equal(1, cfg.Prices[cfg.Reviewers["flex"].PriceKey].Input);
        Assert.True(cfg.Reviewers["ergo"].Hidden);
        // The converted file is current: loading it again changes nothing.
        var text = t.Text;
        ConfigStore.Load(t.Paths);
        Assert.Equal(text, t.Text);
        Assert.Equal(2, t.Files.Length);
    }

    [Fact]
    public void An_old_file_that_cannot_be_converted_is_left_alone()
    {
        var text = """{ "reviewers": { "a": { "kind": "pi", "provider": "openai", "model": "m", "env": ["A"] }, "b": { "kind": "pi", "provider": "openai", "model": "n", "env": ["B"] } } }""";
        using var t = new TempConfig(text);
        Assert.Contains("'openai' reviewers have different \"env\" values", Assert.Throws<ConfigException>(() => ConfigStore.Load(t.Paths)).Message);
        Assert.Equal(text, t.Text);
        Assert.Equal(["config.json"], t.Files);
    }
}
