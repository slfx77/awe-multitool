using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.BinaryIO;

/// <summary>Checks canonical source-relative file paths without interpreting them as local filesystem locations.</summary>
internal static class SourceRelativeFilePath
{
    /// <summary>Accepts canonical source paths, allowing authored backslashes without accepting traversal or rooted aliases.</summary>
    /// <param name="path">The original path within one retained source.</param>
    /// <param name="normalized">The slash-separated path on success, or an empty string on failure.</param>
    /// <returns>Whether the path names a canonical relative file.</returns>
    internal static bool TryNormalize(string path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || path.Contains(':')) return false;
        try
        {
            var candidate = AssetPath.Normalize(path);
            if (candidate.Length == 0 || !string.Equals(candidate, path.Replace('\\', '/'), StringComparison.Ordinal))
                return false;
            normalized = candidate;
            return true;
        }
        catch (ArgumentException) { return false; }
    }
}
