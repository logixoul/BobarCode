using System.Text;
using System.Text.Json;
using Bobar.Core.IO;
using Bobar.Core.Model;

namespace Bobar.Core;

public sealed class ConfigException(string message) : Exception(message);

public static class ConfigStore
{
    /// <summary>The config.json a new user gets.</summary>
    public static readonly string DefaultText = Asset("default-config.json");

    /// <summary>Writes config.json with defaults if it doesn't exist yet.</summary>
    public static void EnsureExists(BobarPaths paths)
    {
        if (!File.Exists(paths.ConfigFile)) RunFiles.WriteTextAtomic(paths.ConfigFile, DefaultText, Redactor.None);
    }

    /// <summary>Read fresh on every CLI call (§4). Converts a file in the old format on disk, keeping a backup.</summary>
    public static AppConfig Load(BobarPaths paths)
    {
        EnsureExists(paths);
        var text = File.ReadAllText(paths.ConfigFile);
        var cfg = Parse(text, paths.ConfigFile);
        // Parsed first, so a file that doesn't convert to a working config is left alone.
        if (OldConfig.Convert(text, paths.ConfigFile) is { } converted)
        {
            var backup = Path.Combine(paths.ConfigDir, "config.old-format.json");
            for (var n = 2; File.Exists(backup) && File.ReadAllText(backup) != text; n++)
                backup = Path.Combine(paths.ConfigDir, $"config.old-format-{n}.json");
            RunFiles.WriteTextAtomic(backup, text, Redactor.None);
            RunFiles.WriteTextAtomic(paths.ConfigFile, converted, Redactor.None);
        }
        return cfg;
    }

    /// <summary>Parses, resolves and validates config.json's text, with no side effects (the GUI reads it this way).</summary>
    public static AppConfig Parse(string text, string file)
    {
        try
        {
            var cfg = JsonSerializer.Deserialize(OldConfig.Convert(text, file) ?? text, BobarJson.Compact.ConfigFile) ?? throw new ConfigException($"{file} is empty");
            return ConfigResolver.Resolve(cfg, file);
        }
        catch (JsonException ex)
        {
            throw new ConfigException($"{file} is not valid: {ex.Message}");
        }
    }

    /// <summary>Sets reviewerInstructions in config.json (the GUI's settings window), leaving the rest of the file, comments
    /// included, as the user wrote it. Throws ConfigException if the file is invalid, so a broken file is never overwritten.</summary>
    public static void SaveReviewerInstructions(BobarPaths paths, string instructions)
    {
        Load(paths);
        var text = SetTopLevelString(File.ReadAllText(paths.ConfigFile), "reviewerInstructions", (instructions ?? "").Trim());
        Parse(text, paths.ConfigFile);
        RunFiles.WriteTextAtomic(paths.ConfigFile, text, Redactor.None);
    }

    /// <summary>Replaces (or adds) one top-level property's value in a JSON object's text.</summary>
    internal static string SetTopLevelString(string json, string name, string value)
    {
        var utf8 = Encoding.UTF8.GetBytes(json);
        var literal = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, BobarJson.Compact.String));
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        reader.Read();
        var bodyStart = (int)reader.BytesConsumed;
        var empty = true;
        (int Start, int End)? found = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            empty = false;
            var match = string.Equals(reader.GetString(), name, StringComparison.OrdinalIgnoreCase);
            reader.Read();
            var start = (int)reader.TokenStartIndex;
            reader.Skip();
            if (match) found = (start, (int)reader.BytesConsumed); // the last one wins, as when parsing
        }
        var (from, to) = found ?? (bodyStart, bodyStart);
        byte[] insert = found is not null ? literal : [.. Encoding.UTF8.GetBytes($"\n  \"{name}\": "), .. literal, .. Encoding.UTF8.GetBytes(empty ? "\n" : ",")];
        return Encoding.UTF8.GetString([.. utf8[..from], .. insert, .. utf8[to..]]);
    }

    /// <summary>One of the files embedded from Config/ (Bobar.Core.csproj).</summary>
    internal static string Asset(string name)
    {
        using var stream = typeof(ConfigStore).Assembly.GetManifestResourceStream("Config/" + name)
            ?? throw new InvalidOperationException($"missing embedded config asset {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
