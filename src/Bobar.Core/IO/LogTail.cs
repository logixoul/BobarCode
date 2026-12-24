using System.Text;

namespace Bobar.Core.IO;

/// <summary>
/// Reads an append-only log bit by bit: each call returns only the lines completed since the last one. A streaming
/// reviewer writes tens of lines a second to a log of several MB, so re-reading it all on every change is too slow.
/// </summary>
public sealed class LogTail(string path)
{
    private long _offset;

    public string Path { get; } = path;

    /// <summary>The new complete lines (a half-written last one waits for its end). Empty when there are none or no file.</summary>
    public IReadOnlyList<string> ReadNew()
    {
        var f = new FileInfo(Path);
        if (!f.Exists || f.Length <= _offset) return [];
        try
        {
            using var fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(_offset, SeekOrigin.Begin);
            var bytes = new byte[Math.Max(0, fs.Length - _offset)];
            var read = fs.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            var end = bytes.AsSpan(0, read).LastIndexOf((byte)'\n');
            if (end < 0) return [];
            _offset += end + 1;
            return Encoding.UTF8.GetString(bytes, 0, end).Split('\n');
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }
}
