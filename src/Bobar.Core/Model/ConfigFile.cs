using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Bobar.Core.Model;

/// <summary>
/// config.json as the user writes it (spec §4). <see cref="ConfigStore.Parse"/> merges its providers over the built-in
/// ones (Config/providers.json) and resolves it to an <see cref="AppConfig"/>, which the rest of the code uses.
/// </summary>
public sealed class ConfigFile
{
    public int MaxRounds { get; set; } = 5;
    public double ReviewerTimeoutMinutes { get; set; } = 30;
    public bool OpenGuiOnDecisions { get; set; } = true;
    public string? ReviewerInstructions { get; set; }
    /// <summary>Provider definitions (<see cref="ProviderEntry"/>), raw because they are merged as JSON.</summary>
    public JsonObject? Providers { get; set; }
    public Dictionary<string, ReviewerEntry>? Reviewers { get; set; }
    public WebSearchConfig? WebSearch { get; set; } = new() { PricePerCall = 0.005 };
}

/// <summary>A reviewer: a name for a model at an effort.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ReviewerEntry
{
    /// <summary>"provider/model": the provider is what's before the first slash, the rest is the model id as the provider knows it.</summary>
    public string Model { get; set; } = "";
    /// <summary>Default: medium if the model offers it, else high.</summary>
    public string? Effort { get; set; }
    public string? ServiceTier { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Incremental { get; set; }
}

/// <summary>How to reach a provider.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ProviderEntry
{
    /// <summary>One of <see cref="ProviderApis"/>. Optional for a provider Pi knows.</summary>
    public string? Api { get; set; }
    public string? BaseUrl { get; set; }
    /// <summary>The keys.env entry that holds the API key (its name, never the key).</summary>
    public string? Key { get; set; }
    /// <summary>More keys.env entries passed to the reviewer's process, for providers that need several.</summary>
    public List<string>? Env { get; set; }
    /// <summary>The executable to run instead of `claude` (claude-code) or `pi` (everything else) on PATH.</summary>
    public string? Command { get; set; }
    public QuirksEntry? Quirks { get; set; }
    /// <summary>Raw Pi settings, merged over what BobarCode generates for this provider in Pi's models.json.</summary>
    public JsonObject? Pi { get; set; }
    public Dictionary<string, ModelEntry>? Models { get; set; }

    /// <summary>Pi ships this provider's URL and models, so only differences need declaring. Set by the resolver.</summary>
    [JsonIgnore] public bool KnownToPi { get; set; }
    /// <summary>Reached over HTTP through Pi, as opposed to a CLI or the fake.</summary>
    [JsonIgnore] public bool UsesPi => Api is not (ProviderApis.ClaudeCode or ProviderApis.Fake);
}

/// <summary>What a model can do and what it costs.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ModelEntry
{
    /// <summary>Overrides the provider's.</summary>
    public string? Api { get; set; }
    public long? Context { get; set; }
    public long? MaxOutput { get; set; }
    public bool? Images { get; set; }
    /// <summary>The effort levels it offers, lightest first: a list, or a map from our level to the value the provider takes.</summary>
    public JsonNode? Efforts { get; set; }
    public Price? Price { get; set; }
    /// <summary>Prices on a service tier, by tier.</summary>
    public Dictionary<string, Price>? TierPrices { get; set; }
    /// <summary>Extra top-level fields for every request (OpenAI-style APIs only).</summary>
    public JsonObject? ExtraBody { get; set; }
    public QuirksEntry? Quirks { get; set; }
    /// <summary>Raw Pi settings, merged over what BobarCode generates for this model in Pi's models.json.</summary>
    public JsonObject? Pi { get; set; }
}

/// <summary>Where an OpenAI-style provider departs from the plain API. For one Pi doesn't know, everything is off by default.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QuirksEntry
{
    /// <summary>Send a session id header (for cache routing, or because the provider requires it).</summary>
    public bool? SessionHeader { get; set; }
    /// <summary>Send instructions with the "developer" role instead of "system".</summary>
    public bool? DeveloperRole { get; set; }
    /// <summary>"max_tokens" (default) or "max_completion_tokens".</summary>
    public string? MaxTokensField { get; set; }
    /// <summary>How the effort is sent: "openai" (reasoning_effort, default), "openrouter", "deepseek", "together", "zai", "qwen"...</summary>
    public string? EffortStyle { get; set; }
}

/// <summary>The values of <see cref="ProviderEntry.Api"/>.</summary>
public static class ProviderApis
{
    public const string OpenAiCompletions = "openai-completions";
    public const string OpenAiResponses = "openai-responses";
    public const string AnthropicMessages = "anthropic-messages";
    public const string Google = "google";
    public const string ClaudeCode = "claude-code";
    public const string Fake = "fake";

    /// <summary>The APIs called over HTTP (through Pi).</summary>
    public static readonly IReadOnlyList<string> Http = [OpenAiCompletions, OpenAiResponses, AnthropicMessages, Google];

    /// <summary>Takes <see cref="ModelEntry.ExtraBody"/>. Null: Pi knows the API and we don't, so it's let through.</summary>
    public static bool TakesExtraBody(string? api) => api is null or OpenAiCompletions or OpenAiResponses;
}
