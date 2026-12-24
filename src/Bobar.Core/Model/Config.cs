using System.Text.Json.Serialization;

namespace Bobar.Core.Model;

/// <summary>config.json (§4) resolved against the built-in providers: what the code works with. Read fresh on every CLI call.
/// The file's own shape is <see cref="ConfigFile"/>.</summary>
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
    /// <summary>The built-in providers with the user's merged over them.</summary>
    public Dictionary<string, ProviderEntry> Providers { get; set; } = new();
    /// <summary>USD per 1M tokens, keyed "provider/model" ("provider/model@tier" on a service tier), from the providers' models.</summary>
    public Dictionary<string, Price> Prices { get; set; } = new();
    /// <summary>Web search for Pi reviewers (Brave Search API). Claude reviewers use their built-in WebSearch.</summary>
    /// <summary>A config without a webSearch section gets the default price; a section without pricePerCall has none (searches then make the cost unknown).</summary>
    public WebSearchConfig WebSearch { get; set; } = new() { PricePerCall = 0.005 };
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

/// <summary>One reviewer, resolved from its <see cref="ReviewerEntry"/> and provider. Runs record it (`run_started`), so its
/// shape must stay readable. Kind-specific fields are simply optional (kept flat on purpose).</summary>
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
    /// <summary>keys.env entries passed to this reviewer's process, and only those (the provider's key first).</summary>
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
    /// Null: every level of the kind (<see cref="ReviewerEfforts.KindLevels"/>). Empty: the model takes no effort.</summary>
    public List<string>? Efforts { get; set; }

    /// <summary>The levels this reviewer accepts: <see cref="Efforts"/>, else the kind's.</summary>
    [JsonIgnore] public IReadOnlyList<string> EffortLevels => Efforts ?? ReviewerEfforts.KindLevels(Kind);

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
