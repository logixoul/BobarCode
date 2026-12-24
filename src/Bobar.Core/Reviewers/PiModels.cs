using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bobar.Core.Model;

namespace Bobar.Core.Reviewers;

/// <summary>
/// The configured providers → Pi's models.json (INFRA_FINDINGS §3; format: Pi's docs/models-configuration.md). A provider
/// Pi knows gets only its key and our differences: a fully described model replaces Pi's entry, a partial one overrides it.
/// `$NAME` is Pi's env interpolation, so the file holds no secrets.
/// </summary>
public static class PiModels
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Json(IReadOnlyDictionary<string, ProviderEntry> providers)
    {
        var all = new JsonObject();
        foreach (var (name, p) in providers)
            // A provider that is neither known nor reachable is unused (the resolver refuses a reviewer on it), and Pi would reject it.
            if (p.UsesPi && (p.KnownToPi || p.BaseUrl is not null)) all[name] = Provider(p);
        return new JsonObject { ["providers"] = all }.ToJsonString(Options) + "\n";
    }

    private static JsonObject Provider(ProviderEntry p)
    {
        var o = new JsonObject();
        if (p.BaseUrl is not null) o["baseUrl"] = p.BaseUrl;
        if (p.Api is not null && !p.KnownToPi) o["api"] = PiApi(p.Api);
        // Pi wants a key even for a server that takes none (e.g. a local one).
        o["apiKey"] = p.Key is not null ? "$" + p.Key : "none";
        if (!p.KnownToPi && p.Api is ProviderApis.OpenAiCompletions or ProviderApis.OpenAiResponses) o["authHeader"] = true;
        var compat = p.KnownToPi ? new JsonObject() : Conservative(p.Api);
        ApplyQuirks(compat, p.Quirks);
        if (compat.Count > 0) o["compat"] = compat;

        var models = new JsonArray();
        var overrides = new JsonObject();
        foreach (var (id, m) in p.Models ?? [])
        {
            var full = ConfigResolver.IsFullDefinition(p, m);
            var entry = Model(p, m, full);
            if (full) { entry.Insert(0, "id", id); models.Add(entry); }
            else if (entry.Count > 0) overrides[id] = entry;
        }
        if (models.Count > 0) o["models"] = models;
        if (overrides.Count > 0) o["modelOverrides"] = overrides;
        if (p.Pi is not null) ConfigResolver.MergeInto(o, p.Pi);
        return o;
    }

    private static JsonObject Model(ProviderEntry p, ModelEntry m, bool full)
    {
        var o = new JsonObject();
        // On a provider Pi knows, the api goes on our models only: its own may use another one.
        if (full && (m.Api ?? (p.KnownToPi ? p.Api : null)) is { } api) o["api"] = PiApi(api);
        var efforts = ConfigResolver.Efforts(m);
        if (full) o["reasoning"] = efforts is null || efforts.Any(e => e.Level != "off");
        if (full || m.Images is not null) o["input"] = m.Images == true ? new JsonArray("text", "image") : new JsonArray("text");
        if (m.Context is { } context) o["contextWindow"] = context;
        if (m.MaxOutput is { } max) o["maxTokens"] = max;
        // For a model Pi knows, a plain list only limits what we offer; Pi keeps its own mapping.
        if (efforts is not null && (full || m.Efforts is JsonObject))
        {
            var map = new JsonObject();
            foreach (var level in ReviewerEfforts.PiLevels) map[level] = efforts.FirstOrDefault(e => e.Level == level).Value;
            o["thinkingLevelMap"] = map;
        }
        // Only for Pi's own cost figure, which BobarCode ignores (Pi requires all four).
        if (full && m.Price is { } c) o["cost"] = new JsonObject { ["input"] = c.Input, ["output"] = c.Output, ["cacheRead"] = c.CacheRead ?? 0, ["cacheWrite"] = c.CacheWrite ?? 0 };
        if (m.ExtraBody is not null) o["samplingParams"] = m.ExtraBody.DeepClone();
        var compat = new JsonObject();
        ApplyQuirks(compat, m.Quirks);
        if (compat.Count > 0) o["compat"] = compat;
        if (m.Pi is not null) ConfigResolver.MergeInto(o, m.Pi);
        return o;
    }

    /// <summary>For a provider Pi doesn't know: no optional fields, since some reject any they don't declare (Lithos: 400).</summary>
    private static JsonObject Conservative(string? api) => api switch
    {
        ProviderApis.OpenAiCompletions => new JsonObject
        {
            ["supportsStore"] = false,
            ["supportsDeveloperRole"] = false,
            ["supportsReasoningEffort"] = true,
            ["supportsUsageInStreaming"] = true,
            ["maxTokensField"] = "max_tokens",
            ["thinkingFormat"] = "openai",
            ["sendSessionAffinityHeaders"] = false,
            ["supportsLongCacheRetention"] = false,
        },
        ProviderApis.OpenAiResponses or ProviderApis.AnthropicMessages => new JsonObject { ["supportsLongCacheRetention"] = false },
        _ => new JsonObject(),
    };

    private static void ApplyQuirks(JsonObject compat, QuirksEntry? q)
    {
        if (q?.SessionHeader is { } session) compat["sendSessionAffinityHeaders"] = session;
        if (q?.DeveloperRole is { } role) compat["supportsDeveloperRole"] = role;
        if (q?.MaxTokensField is { } field) compat["maxTokensField"] = field;
        if (q?.EffortStyle is { } style) compat["thinkingFormat"] = style;
    }

    private static string PiApi(string api) => api == ProviderApis.Google ? "google-generative-ai" : api;
}
