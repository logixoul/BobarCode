using System.Text.Json;
using System.Text.Json.Nodes;
using Bobar.Core.Model;

namespace Bobar.Core;

/// <summary>
/// Converts a config.json from before 2026-12-25, when each reviewer named its kind, provider, env and efforts and the
/// prices were one table. What the built-in providers already say is left out, so it stays up to date with BobarCode.
/// </summary>
public static class OldConfig
{
    /// <summary>The text in the current format, or null when it already is (or isn't JSON at all: the parser reports that).</summary>
    public static string? Convert(string text, string file)
    {
        JsonObject old;
        try
        {
            if (JsonNode.Parse(text, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is not JsonObject o) return null;
            old = o;
            var isOld = old["prices"] is JsonObject || (old["reviewers"] as JsonObject)?.Any(r => r.Value is JsonObject e && (e["kind"] ?? e["provider"] ?? e["thinking"]) is not null) == true;
            if (!isOld) return null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return null; }

        try { return Convert(old, file); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or JsonException)
        {
            throw new ConfigException($"{file} is in the old format and could not be converted: {ex.Message}");
        }
    }

    private static string Convert(JsonObject old, string file)
    {
        var providers = new JsonObject();
        JsonObject Provider(string name) => Child(providers, name);
        JsonObject Model(string provider, string id) => Child(Child(Provider(provider), "models"), id);

        var reviewers = new JsonObject();
        var env = new Dictionary<string, List<string[]>>();
        var commands = new Dictionary<string, List<string?>>();
        var tiers = new HashSet<string>();
        foreach (var (name, node) in old["reviewers"] as JsonObject ?? [])
        {
            if (node is not JsonObject r) continue;
            var kind = Str(r, "kind") ?? ReviewerKinds.Pi;
            var provider = kind switch
            {
                ReviewerKinds.Claude => "claude-code",
                ReviewerKinds.Fake => "fake",
                _ => Str(r, "provider") ?? throw new ConfigException($"{file}: reviewer '{name}' needs a provider"),
            };
            var model = Str(r, "model") ?? "";
            var entry = new JsonObject { ["model"] = $"{provider}/{model}" };
            if (Str(r, kind == ReviewerKinds.Claude ? "effort" : "thinking") is { } effort) entry["effort"] = effort;
            if (kind == ReviewerKinds.Pi && Str(r, "serviceTier") is { } tier) { entry["serviceTier"] = tier; tiers.Add(tier); }
            foreach (var flag in new[] { "hidden", "incremental" })
                if (r[flag]?.GetValue<bool>() == true) entry[flag] = true;
            reviewers[name] = entry;

            Add(commands, provider, Str(r, "command"));
            var builtIn = ConfigResolver.BuiltIn.GetValueOrDefault(provider);
            var known = builtIn?.Models?.GetValueOrDefault(model);
            if (kind == ReviewerKinds.Pi)
            {
                Add(env, provider, [.. (r["env"] as JsonArray ?? []).Select(e => e!.GetValue<string>())]);
                if (builtIn is { KnownToPi: false } && known is null) Model(provider, model);
            }
            if (r["efforts"] is JsonArray { Count: > 0 } efforts)
            {
                var levels = efforts.Select(e => e!.GetValue<string>()).ToList();
                IEnumerable<string>? same = ConfigResolver.Efforts(known)?.Select(e => e.Level) ?? (kind == ReviewerKinds.Claude ? ReviewerEfforts.ClaudeLevels : null);
                if (same is null || !same.SequenceEqual(levels)) Model(provider, model)["efforts"] = efforts.DeepClone();
            }
        }

        foreach (var (provider, all) in commands)
        {
            if (all.Distinct().Count() > 1) throw Conflict(file, provider, "command");
            if (all[0] is { } command) Provider(provider)["command"] = command;
        }
        foreach (var (provider, all) in env)
        {
            if (all.Select(e => string.Join(',', e)).Distinct().Count() > 1) throw Conflict(file, provider, "env");
            if (all[0].Length == 0 || all[0] is [var only] && only == ConfigResolver.BuiltIn.GetValueOrDefault(provider)?.Key) continue;
            Provider(provider)["key"] = all[0][0];
            if (all[0].Length > 1) Provider(provider)["env"] = new JsonArray([.. all[0][1..].Select(e => (JsonNode?)e)]);
        }

        foreach (var (key, price) in old["prices"] as JsonObject ?? [])
        {
            var slash = key.IndexOf('/');
            if (slash <= 0 || price is not JsonObject p) continue;
            var (provider, model) = (key[..slash], key[(slash + 1)..]);
            // Subscriptions cost nothing here, so the old table's rows for them were never used.
            if (ConfigResolver.BuiltIn.GetValueOrDefault(provider) is { UsesPi: false }) continue;
            string? tier = null;
            if (model.LastIndexOf('@') is > 0 and var at && tiers.Contains(model[(at + 1)..])) (model, tier) = (model[..at], model[(at + 1)..]);
            if (tier is not null) Child(Model(provider, model), "tierPrices")[tier] = p.DeepClone();
            else if (!Same(p, ConfigResolver.BuiltIn.GetValueOrDefault(provider)?.Models?.GetValueOrDefault(model)?.Price)) Model(provider, model)["price"] = p.DeepClone();
        }

        var result = new JsonObject();
        foreach (var (key, value) in old)
            if (!key.Equals("reviewers", StringComparison.OrdinalIgnoreCase) && !key.Equals("prices", StringComparison.OrdinalIgnoreCase))
                result[key] = value?.DeepClone();
        result["reviewers"] = reviewers;
        if (providers.Count > 0) result["providers"] = providers;
        return JsonSerializer.Serialize(result, BobarJson.Indented.JsonObject) + "\n";
    }

    private static ConfigException Conflict(string file, string provider, string field)
        => new($"{file} is in the old format and can't be converted by itself: its '{provider}' reviewers have different \"{field}\" values, which now belong to the provider. "
               + "Make them the same, or define a second provider (README, \"Configure reviewers\").");

    private static bool Same(JsonObject p, Price? q)
    {
        double? Num(string name) => p[name]?.GetValue<double>();
        return q is not null && (Num("input") ?? 0) == q.Input && (Num("output") ?? 0) == q.Output && Num("cacheRead") == q.CacheRead && Num("cacheWrite") == q.CacheWrite;
    }

    private static void Add<T>(Dictionary<string, List<T>> to, string key, T value)
    {
        if (!to.TryGetValue(key, out var list)) to[key] = list = [];
        list.Add(value);
    }

    private static JsonObject Child(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject o) return o;
        parent[name] = o = new JsonObject();
        return o;
    }

    private static string? Str(JsonObject o, string name) => o[name]?.GetValue<string>() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}
