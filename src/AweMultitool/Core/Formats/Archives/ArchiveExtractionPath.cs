namespace AweMultitool.Core.Formats.Archives;

/// <summary>
///     Maps an in-container entry name onto a safe path under an output root.
/// </summary>
/// <remarks>
///     Entry names come from untrusted container metadata, so they are sanitised rather than trusted:
///     traversal segments are dropped, path separators normalised, characters illegal on Windows replaced,
///     and reserved device names escaped. The result is verified to stay under the root.
/// </remarks>
public static class ArchiveExtractionPath
{
    // File trees produced on one host are routinely copied to another. Use the Windows superset
    // everywhere so an export planned on Linux cannot collapse or become illegal when opened on
    // Windows later.
    private const string PortableInvalidCharacters = "<>:\"/\\|?*";

    private static readonly string[] ReservedDeviceNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    ];

    public static string Resolve(string root, string entryName)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(entryName);

        var rootFull = Path.GetFullPath(root);
        var segments = CanonicalRelativePath(entryName).Split('/');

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

    /// <summary>
    ///     Returns the portable, slash-separated relative path that <see cref="Resolve" /> will use.
    ///     Callers that reserve several destinations should compare this value, not the unsanitised
    ///     metadata, because different source names can map to the same safe path.
    /// </summary>
    public static string CanonicalRelativePath(string entryName)
    {
        ArgumentNullException.ThrowIfNull(entryName);

        var segments = entryName
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static segment => segment is not ("." or ".."))
            .Select(SanitiseSegment)
            .ToArray();

        return segments.Length == 0 ? "unnamed" : string.Join('/', segments);
    }

    private static string SanitiseSegment(string segment)
    {
        var cleaned = new string(segment.Select(static character =>
                    character < ' ' || PortableInvalidCharacters.Contains(character) ? '_' : character)
                .ToArray())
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