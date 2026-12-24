using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Bobar.Core.Model;

namespace Bobar.Core;

/// <summary>config.json + the built-in providers → <see cref="AppConfig"/> (§4).</summary>
public static partial class ConfigResolver
{
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Parsed anew each time: a JsonObject isn't safe to share between threads, not even for reading.</summary>
    private static JsonObject BuiltInJson() => (JsonObject)JsonNode.Parse(ConfigStore.Asset("providers.json"), documentOptions: Lenient)!;

    /// <summary>The providers BobarCode ships, without anything from a config.json.</summary>
    public static readonly IReadOnlyDictionary<string, ProviderEntry> BuiltIn = Merge(null, "providers.json");

    public static AppConfig Resolve(ConfigFile f, string file)
    {
        if (f.MaxRounds < 1) throw new ConfigException($"{file}: maxRounds must be ≥ 1");
        if (f.ReviewerTimeoutMinutes <= 0) throw new ConfigException($"{file}: reviewerTimeoutMinutes must be > 0");
        var providers = Merge(f.Providers, file);
        var cfg = new AppConfig
        {
            MaxRounds = f.MaxRounds,
            ReviewerTimeoutMinutes = f.ReviewerTimeoutMinutes,
            OpenGuiOnDecisions = f.OpenGuiOnDecisions,
            ReviewerInstructions = f.ReviewerInstructions ?? "",
            WebSearch = f.WebSearch ?? new WebSearchConfig { Env = null },
            Providers = providers,
        };
        foreach (var (name, p) in providers)
            foreach (var (id, m) in p.Models ?? [])
            {
                if (m.Price is { } price) cfg.Prices[$"{name}/{id}"] = price;
                foreach (var (tier, tp) in m.TierPrices ?? []) cfg.Prices[$"{name}/{id}@{tier}"] = tp;
            }
        foreach (var (name, r) in f.Reviewers ?? [])
        {
            if (name.Contains('@'))
                throw new ConfigException($"{file}: reviewer '{name}': '@' is reserved for the effort (e.g. {name.Replace("@", "")}@high)");
            cfg.Reviewers[name] = Reviewer(r ?? new ReviewerEntry(), providers, $"{file}: reviewer '{name}'");
        }
        return cfg;
    }

    private static ReviewerConfig Reviewer(ReviewerEntry r, Dictionary<string, ProviderEntry> providers, string who)
    {
        var slash = r.Model.IndexOf('/');
        if (slash <= 0 || slash == r.Model.Length - 1)
            throw new ConfigException($"{who} needs a model as \"provider/model\", e.g. \"openrouter/z-ai/glm-5.3\"");
        var (provider, model) = (r.Model[..slash], r.Model[(slash + 1)..]);
        if (!providers.TryGetValue(provider, out var p))
            throw new ConfigException($"{who}: there is no provider '{provider}'. Define it under \"providers\" (api, baseUrl, key), or use one of: {string.Join(", ", providers.Keys)}");
        var m = p.Models?.GetValueOrDefault(model);
        if (p.UsesPi && !p.KnownToPi)
        {
            if (p.BaseUrl is null) throw new ConfigException($"{who}: provider '{provider}' needs a baseUrl");
            if ((m?.Api ?? p.Api) is null) throw new ConfigException($"{who}: provider '{provider}' needs an api ({string.Join(" | ", ProviderApis.Http)})");
            // Pi would give an undeclared model the settings of the provider's first one.
            if (m is null) throw new ConfigException($"{who}: provider '{provider}' has no model '{model}'. Declare it under its \"models\"; it has: {string.Join(", ", p.Models?.Keys.ToArray() ?? [])}");
        }

        var cfg = new ReviewerConfig { Model = model, Command = p.Command, Hidden = r.Hidden, Incremental = r.Incremental };
        if (p.Api == ProviderApis.Fake)
        {
            cfg.Kind = ReviewerKinds.Fake;
            return cfg;
        }
        cfg.Kind = p.Api == ProviderApis.ClaudeCode ? ReviewerKinds.Claude : ReviewerKinds.Pi;
        cfg.Efforts = Efforts(m)?.Select(e => e.Level).ToList()
                      ?? (p.UsesPi && IsFullDefinition(p, m) ? ["low", "medium", "high"] : null); // what Pi sends for a model without a map
        var levels = cfg.EffortLevels;
        var effort = r.Effort ?? (levels.Count == 0 ? null : levels.Contains("medium") ? "medium" : levels.Contains("high") ? "high" : levels[^1]);
        if (effort is not null && !levels.Contains(effort))
            throw new ConfigException($"{who}: {r.Model} has no effort '{effort}'. It offers: {(levels.Count == 0 ? "none" : string.Join(", ", levels))}");
        if (cfg.Kind == ReviewerKinds.Claude)
        {
            if (r.ServiceTier is not null) throw new ConfigException($"{who}: a claude-code reviewer has no serviceTier");
            cfg.Effort = effort;
            return cfg;
        }
        cfg.Provider = provider;
        cfg.Thinking = effort ?? "off";
        cfg.ServiceTier = r.ServiceTier;
        cfg.Env = [.. (p.Key is null ? [] : new[] { p.Key }).Concat(p.Env ?? []).Distinct()];
        return cfg;
    }

    /// <summary>The entry describes the whole model, rather than differences from Pi's own entry for it: always for a provider
    /// Pi doesn't know, and when it gives a context size.</summary>
    public static bool IsFullDefinition(ProviderEntry p, ModelEntry? m) => !p.KnownToPi || m?.Context is not null;

    /// <summary>A model's effort levels, lightest first, with the value the provider takes for each. Null when it declares none.</summary>
    public static List<(string Level, string Value)>? Efforts(ModelEntry? m) => m?.Efforts switch
    {
        JsonArray a => [.. a.Select(e => (Text(e), Text(e)))],
        JsonObject o => [.. o.Select(e => (e.Key, Text(e.Value)))],
        _ => null,
    };

    private static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static Dictionary<string, ProviderEntry> Merge(JsonObject? user, string file)
    {
        var builtIn = BuiltInJson();
        var merged = BuiltInJson();
        Dictionary<string, ProviderEntry> providers;
        try
        {
            if (user is not null) MergeInto(merged, user);
            providers = JsonSerializer.Deserialize(merged, BobarJson.Compact.DictionaryStringProviderEntry)!;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) // ArgumentException: a duplicate key
        {
            throw new ConfigException($"{file}: providers: {ex.Message}");
        }
        foreach (var (name, p) in providers)
        {
            var who = $"{file}: provider '{name}'";
            p.KnownToPi = builtIn[name] is JsonObject b && b["baseUrl"] is null && p.UsesPi;
            if (name.Contains('/')) throw new ConfigException($"{who}: a provider's name can't contain '/'");
            if (p.Api is not null && p.Api is not (ProviderApis.ClaudeCode or ProviderApis.Fake) && !ProviderApis.Http.Contains(p.Api))
                throw new ConfigException($"{who} has unknown api '{p.Api}' ({string.Join(" | ", ProviderApis.Http)} | {ProviderApis.ClaudeCode})");
            // Never echoes the value: it may be the key itself, pasted in the wrong place.
            foreach (var env in (p.Env ?? []).Append(p.Key))
                if (env is not null && !EnvNameRe().IsMatch(env))
                    throw new ConfigException($"{who}: \"key\" and \"env\" take names of keys.env entries (like ACME_API_KEY), not the keys themselves");
            foreach (var (id, m) in p.Models ?? []) Check(p, m, $"{who}, model '{id}'");
        }
        return providers;
    }

    private static void Check(ProviderEntry p, ModelEntry m, string who)
    {
        if (m.Api is not null && !ProviderApis.Http.Contains(m.Api))
            throw new ConfigException($"{who} has unknown api '{m.Api}' ({string.Join(" | ", ProviderApis.Http)})");
        if (m.Context <= 0 || m.MaxOutput <= 0) throw new ConfigException($"{who}: context and maxOutput must be > 0");
        if (m.ExtraBody is not null && !ProviderApis.TakesExtraBody(m.Api ?? p.Api))
            throw new ConfigException($"{who}: extraBody only works with the openai-* APIs");
        if (m.Efforts is null) return;
        if (Efforts(m) is not { } efforts) throw new ConfigException($"{who}: efforts must be a list or a map");
        IReadOnlyList<string> known = p.Api == ProviderApis.ClaudeCode ? ReviewerEfforts.ClaudeLevels : ReviewerEfforts.PiLevels;
        foreach (var (level, value) in efforts)
        {
            if (!known.Contains(level)) throw new ConfigException($"{who} lists unknown effort '{level}' ({string.Join(" | ", known)})");
            if (value.Length == 0) throw new ConfigException($"{who}: effort '{level}' needs the value the provider takes, as text");
        }
    }

    /// <summary>Objects merge field by field, null removes, anything else replaces.</summary>
    internal static void MergeInto(JsonObject into, JsonObject from)
    {
        foreach (var (key, value) in from)
        {
            if (value is null) into.Remove(key);
            else if (value is JsonObject o)
            {
                if (into[key] is not JsonObject target) into[key] = target = new JsonObject();
                MergeInto(target, o);
            }
            else into[key] = value.DeepClone();
        }
    }

    [GeneratedRegex("^[A-Z_][A-Z0-9_]*$")]
    private static partial Regex EnvNameRe();
}
