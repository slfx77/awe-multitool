namespace AweMultitool.Core.Formats.Archives;

/// <summary>
/// Maps an in-container entry name onto a safe path under an output root.
/// </summary>
/// <remarks>
/// Entry names come from untrusted container metadata, so they are sanitised rather than trusted:
/// traversal segments are dropped, path separators normalised, characters illegal on Windows replaced,
/// and reserved device names escaped. The result is verified to stay under the root.
/// </remarks>
public static class ArchiveExtractionPath
{
    private static readonly string[] ReservedDeviceNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    public static string Resolve(string root, string entryName)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(entryName);

        var rootFull = Path.GetFullPath(root);
        var segments = entryName
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static segment => segment is not ("." or ".."))
            .Select(SanitiseSegment)
            .ToArray();

        if (segments.Length == 0)
        {
            segments = ["unnamed"];
        }

        var combined = Path.GetFullPath(Path.Combine([rootFull, .. segments]));

        // Belt and braces: even after sanitising, refuse anything that escaped the root.
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var prefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(prefix, comparison))
        {
            throw new InvalidDataException(
                $"Entry '{entryName}' resolves outside the output directory and was refused.");
        }

        return combined;
    }

    private static string SanitiseSegment(string segment)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(segment.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray())
            .TrimEnd(' ', '.');

        if (cleaned.Length == 0)
        {
            return "_";
        }

        var stem = Path.GetFileNameWithoutExtension(cleaned);
        return Array.Exists(ReservedDeviceNames,
            name => string.Equals(name, stem, StringComparison.OrdinalIgnoreCase))
            ? "_" + cleaned
            : cleaned;
    }
}
