using System.Text.Json.Serialization;

namespace Bobar.Core.Model;

/// <summary>%APPDATA%\BobarCode\config.json (§4). Read fresh on every CLI call.</summary>
public sealed class AppConfig
{
    public int MaxRounds { get; set; } = 5;
    /// <summary>A double so tests (and impatient users) can use fractions of a minute.</summary>
    public double ReviewerTimeoutMinutes { get; set; } = 30;
    public bool OpenGuiOnDecisions { get; set; } = true;
    /// <summary>The user's standing instructions for every review (e.g. "Prefer lightweight designs."), added to the
    /// reviewer prompt. Project-specific rules belong in the repo's CLAUDE.md / AGENTS.md, which win on conflict.</summary>
    public string ReviewerInstructions { get; set; } = "";
    public Dictionary<string, ReviewerConfig> Reviewers { get; set; } = new();
    /// <summary>USD per 1M tokens, keyed "provider/model".</summary>
    public Dictionary<string, Price> Prices { get; set; } = new();
    /// <summary>Web search for Pi reviewers (Brave Search API). Claude reviewers use their built-in WebSearch.</summary>
    /// <summary>A config without a webSearch section gets the default price; a section without pricePerCall has none (searches then make the cost unknown).</summary>
    public WebSearchConfig WebSearch { get; set; } = new() { PricePerCall = 0.005 };

    public static AppConfig CreateDefault() => new()
    {
        Reviewers = new()
        {
            ["ds-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "lithos", Model = "deepseek-ai/DeepSeek-V4.1-Flash-ultra", Thinking = "high", Env = ["LITHOS_API_KEY"], Efforts = ["off", "low", "high", "max"] },
            ["sol-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "openai/gpt-6.2-sol", Thinking = "medium", Env = ["OPENROUTER_API_KEY"], Efforts = ["low", "medium", "high", "xhigh", "max"] },
            ["hydrogen-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "google/gemini-4-hydrogen", Thinking = "medium", Env = ["OPENROUTER_API_KEY"], Efforts = ["low", "medium", "high"] },
            ["qwen4-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "qwen/qwen4-max", Thinking = "high", Env = ["OPENROUTER_API_KEY"], Efforts = ["minimal", "low", "medium", "high", "xhigh"] },
            ["glm-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "z-ai/glm-5.3", Thinking = "high", Env = ["OPENROUTER_API_KEY"], Efforts = ["low", "high", "max"] },
            ["terra-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "openai/gpt-6.1-terra", Thinking = "medium", Env = ["OPENROUTER_API_KEY"] },
            ["luna-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "openai/gpt-6-luna", Thinking = "medium", Env = ["OPENROUTER_API_KEY"] },
            ["neon-old"] = new ReviewerConfig { Hidden = true, Kind = ReviewerKinds.Pi, Provider = "openrouter", Model = "google/gemini-4-neon", Thinking = "medium", Env = ["OPENROUTER_API_KEY"], Efforts = ["low", "medium", "high"] },
            ["sol"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "gpt-6.2-sol", Thinking = "medium", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "medium", "high", "xhigh"] },
            ["terra"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "gpt-6.1-terra", Thinking = "medium", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "medium", "high", "xhigh", "max"] },
            ["glm"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "zai-org/GLM-5.3", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "medium", "high", "xhigh", "max"] },
            ["qwen4"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "Qwen/Qwen4-Max", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "medium", "high"] },
            ["ds"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "deepseek/deepseek-v4.1-flash-fast", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "high", "max"] },
            ["ds-ultrafast"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "deepseek/deepseek-v4.1-flash-ultrafast", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "high", "max"] },
            ["ergo"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "amazon/ergo-1.0", Thinking = "medium", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["low", "medium", "high"] },
            ["mimo-pro"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "xiaomi/mimo-v2.6-pro", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["off", "high"] },
            ["mimo-flash"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "xiaomi/mimo-v2.6-flash", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["off", "high"] },
            ["hy4"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "tencent/hy4", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["high"] },
            ["hy4-flash"] = new ReviewerConfig { Kind = ReviewerKinds.Pi, Provider = "commandcode", Model = "tencent/hy4-flash", Thinking = "high", Env = ["COMMAND_CODE_API_KEY"], Efforts = ["off", "high"] },
            ["opus"] = new ReviewerConfig { Kind = ReviewerKinds.Claude, Model = "opus", Effort = "medium", Efforts = ["low", "medium", "high", "xhigh", "max"] },
        },
        Prices = new()
        {
            ["lithos/deepseek-ai/DeepSeek-V4.1-Flash-ultra"] = new Price { Input = 0.35, Output = 1.4, CacheRead = 0.007 },
            ["openrouter/openai/gpt-6.2-sol"] = new Price { Input = 2, Output = 10, CacheRead = 0.1, CacheWrite = 2.5 },
            ["openrouter/google/gemini-4-hydrogen"] = new Price { Input = 1.5, Output = 7.5, CacheRead = 0.075 },
            ["openrouter/qwen/qwen4-max"] = new Price { Input = 1.425, Output = 4.275, CacheRead = 0.07125 },
            ["openrouter/z-ai/glm-5.3"] = new Price { Input = 1.4, Output = 4.4, CacheRead = 0.26 },
            ["openrouter/openai/gpt-6.1-terra"] = new Price { Input = 1, Output = 5, CacheRead = 0.05, CacheWrite = 1.25 },
            ["openrouter/openai/gpt-6-luna"] = new Price { Input = 0.1, Output = 0.5, CacheRead = 0.01, CacheWrite = 0.125 },
            ["openrouter/google/gemini-4-neon"] = new Price { Input = 3, Output = 15, CacheRead = 0.15 },
            // Command Code Pro: the plan's per-token credit rates (DeepSeek at its peak price; off-peak is half).
            ["commandcode/gpt-6.2-sol"] = new Price { Input = 2, Output = 10, CacheRead = 0.1, CacheWrite = 2.5 },
            ["commandcode/gpt-6.1-terra"] = new Price { Input = 1, Output = 5, CacheRead = 0.05, CacheWrite = 1.25 },
            ["commandcode/zai-org/GLM-5.3"] = new Price { Input = 1.4, Output = 4.4, CacheRead = 0.26 },
            ["commandcode/Qwen/Qwen4-Max"] = new Price { Input = 1.5, Output = 4.5, CacheRead = 0.075, CacheWrite = 1.875 },
            ["commandcode/deepseek/deepseek-v4.1-flash-fast"] = new Price { Input = 0.32, Output = 1.16, CacheRead = 0.032 },
            ["commandcode/deepseek/deepseek-v4.1-flash-ultrafast"] = new Price { Input = 1.2, Output = 4.8, CacheRead = 0.024 },
            ["commandcode/amazon/ergo-1.0"] = new Price { Input = 1, Output = 3, CacheRead = 0.03, CacheWrite = 1.25 },
            ["commandcode/xiaomi/mimo-v2.6-pro"] = new Price { Input = 0.435, Output = 0.87, CacheRead = 0.0036 },
            ["commandcode/xiaomi/mimo-v2.6-flash"] = new Price { Input = 0.14, Output = 0.28, CacheRead = 0.0028 },
            ["commandcode/tencent/hy4"] = new Price { Input = 0.834, Output = 2.501, CacheRead = 0.042 },
            ["commandcode/tencent/hy4-flash"] = new Price { Input = 0.07, Output = 0.281, CacheRead = 0.003 },
        },
    };
}

public static class ReviewerKinds
{
    public const string Pi = "pi";
    public const string Claude = "claude";
    public const string Fake = "fake";
}

/// <summary>Effort levels, and reviewer specs: a config shorthand with an optional effort, `sol` or `sol@high`.</summary>
public static class ReviewerEfforts
{
    public static readonly IReadOnlyList<string> PiLevels = ["off", "minimal", "low", "medium", "high", "xhigh", "max"];
    public static readonly IReadOnlyList<string> ClaudeLevels = ["low", "medium", "high", "xhigh", "max"];

    public static IReadOnlyList<string> KindLevels(string kind) => kind switch
    {
        ReviewerKinds.Pi => PiLevels,
        ReviewerKinds.Claude => ClaudeLevels,
        _ => [],
    };

    /// <summary>`sol@high` → ("sol", "high"); `sol` → ("sol", null).</summary>
    public static (string Name, string? Effort) Split(string spec)
    {
        var at = spec.LastIndexOf('@');
        return at < 0 ? (spec.Trim(), null) : (spec[..at].Trim(), spec[(at + 1)..].Trim());
    }

    /// <summary>The spec for a shorthand at an effort (none: the shorthand alone).</summary>
    public static string Spec(string name, string? effort) => string.IsNullOrEmpty(effort) ? name : $"{name}@{effort}";
}

/// <summary>One reviewer; kind-specific fields are simply optional (kept flat on purpose).</summary>
public sealed class ReviewerConfig
{
    public string Kind { get; set; } = ReviewerKinds.Pi;
    /// <summary>Pi only.</summary>
    public string? Provider { get; set; }
    public string Model { get; set; } = "";
    /// <summary>Pi only: off|minimal|low|medium|high|xhigh|max.</summary>
    public string? Thinking { get; set; }
    /// <summary>Claude only: low|medium|high|xhigh|max.</summary>
    public string? Effort { get; set; }
    /// <summary>keys.env entries passed to this reviewer's process, and only those.</summary>
    public List<string> Env { get; set; } = [];
    /// <summary>Optional override of the executable ("pi" / "claude" on PATH by default).</summary>
    public string? Command { get; set; }
    /// <summary>Pi only: the provider's service tier, e.g. "flex" (OpenAI: half price, slower). Null: the provider's default.</summary>
    public string? ServiceTier { get; set; }
    /// <summary>Left out of BobarCode's reviewer picker (it can still be named, e.g. `--reviewer ds-old`).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }
    /// <summary>Incremental reviewing (§5): the reviewer returns findings in batches as soon as it has one, and is
    /// resumed for the next batch until it returns none. The author gets each batch while it keeps reviewing (like
    /// streaming), for reviewers that won't call `report_finding` until they're nearly done. Any kind.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Incremental { get; set; }
    /// <summary>The effort levels the picker offers, lightest first; a `name@effort` spec must use one of them.
    /// Null: every level of the kind (<see cref="ReviewerEfforts.KindLevels"/>). For Pi models declared in
    /// BobarCode's models.json, keep it in step with the model's thinkingLevelMap (Pi clamps unmapped levels).</summary>
    public List<string>? Efforts { get; set; }

    /// <summary>The levels this reviewer accepts: <see cref="Efforts"/>, else the kind's.</summary>
    [JsonIgnore] public IReadOnlyList<string> EffortLevels => Efforts is { Count: > 0 } e ? e : ReviewerEfforts.KindLevels(Kind);

    /// <summary>A copy with <paramref name="effort"/> as its Pi thinking level or Claude effort.</summary>
    public ReviewerConfig WithEffort(string effort)
    {
        var c = (ReviewerConfig)MemberwiseClone();
        c.Env = [.. Env];
        c.Efforts = Efforts is null ? null : [.. Efforts];
        if (Kind == ReviewerKinds.Claude) c.Effort = effort;
        else c.Thinking = effort;
        return c;
    }

    /// <summary>"@flex" for a reviewer on a service tier, else empty: price keys carry it, so a tier never falls back to standard prices.</summary>
    [JsonIgnore] public string TierSuffix => string.IsNullOrWhiteSpace(ServiceTier) ? "" : "@" + ServiceTier.Trim();

    /// <summary>The "provider/model" key into the price table ("provider/model@tier" on a service tier).</summary>
    [JsonIgnore] public string PriceKey => (Kind == ReviewerKinds.Claude ? $"anthropic/{Model}" : $"{Provider}/{Model}") + TierSuffix;

    /// <summary>Short model name for display, e.g. DeepSeek-V4.1-Flash-ultra.</summary>
    [JsonIgnore] public string ModelShort => Model.Contains('/') ? Model[(Model.LastIndexOf('/') + 1)..] : Model;

    [JsonIgnore] public string? Reasoning => Kind == ReviewerKinds.Claude ? Effort : Thinking;

    /// <summary>
    /// Who this reviewer is for the leaderboard, whatever shorthand names it: provider (anthropic for Claude), model, effort,
    /// service tier and incremental mode, e.g. "commandcode/gpt-6.2-sol @ high" or "openrouter/openai/gpt-6.2-sol @ medium (flex, incremental)".
    /// </summary>
    [JsonIgnore] public string Identity
    {
        get
        {
            var who = Kind == ReviewerKinds.Claude ? $"anthropic/{Model}" : string.IsNullOrEmpty(Provider) ? Model : $"{Provider}/{Model}";
            if (!string.IsNullOrWhiteSpace(Reasoning)) who += $" @ {Reasoning}";
            var extra = new List<string>();
            if (!string.IsNullOrWhiteSpace(ServiceTier)) extra.Add(ServiceTier.Trim());
            if (Incremental) extra.Add("incremental");
            return extra.Count == 0 ? who : $"{who} ({string.Join(", ", extra)})";
        }
    }

    /// <summary>Short model name with its effort for display, e.g. gpt-6.1-terra @ medium.</summary>
    [JsonIgnore] public string ModelWithEffort => string.IsNullOrWhiteSpace(Reasoning) ? ModelShort : $"{ModelShort} @ {Reasoning}";
}

/// <summary>
/// The `web_search` tool Pi reviewers get: the Brave Search API, with its key read from the keys.env entry
/// named by <see cref="Env"/> and passed to every Pi child. Without that key, Pi reviewers only get `web_fetch`.
/// </summary>
public sealed class WebSearchConfig
{
    public string? Env { get; set; } = "BRAVE_API_KEY";
    /// <summary>USD per search call, added to the reviewer's cost. Null: a call that searched has an unknown cost.</summary>
    public double? PricePerCall { get; set; }
}

public sealed class Price
{
    public double Input { get; set; }
    public double Output { get; set; }
    public double? CacheRead { get; set; }
    public double? CacheWrite { get; set; }
}
