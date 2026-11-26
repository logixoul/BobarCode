using System.Text.RegularExpressions;

namespace Bobar.Core.Loop;

/// <summary>A discussion's attached images (§8b), checked by content: PNG, JPEG, GIF or WebP, which both kinds of
/// participant read natively (Claude Code's Read takes png/jpg/jpeg/gif/webp; Pi's read also bmp).</summary>
public static class Attachments
{
    public sealed record Image(string Name, byte[] Data);

    private static readonly Regex Unsafe = new("[^A-Za-z0-9._-]");

    /// <summary>The extension for the image's format, from its first bytes; null when it isn't one of the four.</summary>
    internal static string? Extension(ReadOnlySpan<byte> b)
    {
        if (b.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A])) return ".png";
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return ".jpg";
        if (b.StartsWith("GIF8"u8)) return ".gif";
        if (b.Length >= 12 && b.StartsWith("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return ".webp";
        return null;
    }

    /// <summary>Each image as `&lt;n&gt;-&lt;its name&gt;.&lt;ext&gt;`. Throws <see cref="IOException"/> with a message for the user.</summary>
    public static List<Image> Prepare(IReadOnlyList<string> paths)
    {
        var images = new List<Image>();
        foreach (var raw in paths)
        {
            string path;
            byte[] data;
            try
            {
                path = Path.GetFullPath(raw);
                if (!File.Exists(path)) throw new IOException($"--image {path} does not exist.");
                data = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                throw new IOException($"--image '{raw}' can't be read: {ex.Message}", ex);
            }
            var ext = Extension(data) ?? throw new IOException($"--image {path} isn't a PNG, JPEG, GIF or WebP image (judged by its content). Convert it to PNG first.");
            var stem = Unsafe.Replace(Path.GetFileNameWithoutExtension(path), "_").Trim('.');
            if (stem.Length > 60) stem = stem[..60];
            images.Add(new Image($"{images.Count + 1}-{(stem.Length == 0 ? "image" : stem)}{ext}", data));
        }
        return images;
    }
}
