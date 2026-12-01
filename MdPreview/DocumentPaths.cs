using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MdPreview;

static class DocumentPaths
{
    public static string ResolveFilePath(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new StringBuilder(260);
        uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (length >= buffer.Capacity)
        {
            buffer.EnsureCapacity(checked((int)length + 1));
            length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (length == 0 || length >= buffer.Capacity)
            return Path.GetFullPath(path);

        string resolved = buffer.ToString();
        if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + resolved[8..];
        return resolved.StartsWith(@"\\?\", StringComparison.Ordinal) ? resolved[4..] : resolved;
    }

    public static string? ResolveMarkdownLink(string documentPath, string href)
    {
        string? candidate = ResolveRelativeLocalPath(documentPath, href);
        return Path.GetExtension(candidate)?.ToLowerInvariant() is ".md" or ".markdown" ? candidate : null;
    }

    public static string? ResolveRelativeLocalPath(string documentPath, string href)
    {
        int separator = href.AsSpan().IndexOfAny('?', '#');
        string relativePath = Uri.UnescapeDataString(separator < 0 ? href : href[..separator]);
        if (relativePath.Length == 0 || Path.IsPathRooted(relativePath) || relativePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            relativePath.Contains(':')) return null;

        string candidate = Path.GetFullPath(relativePath, Path.GetDirectoryName(documentPath)!);
        return candidate.StartsWith(@"\\", StringComparison.Ordinal) ? null : candidate;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);
}
