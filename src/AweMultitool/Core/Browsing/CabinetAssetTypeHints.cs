using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Classifies cabinet filenames for display filters without reading or validating their payloads.</summary>
/// <remarks>These hints neither claim decoder support nor restrict exports. OMT remains a mixed-resource archive.</remarks>
public static class CabinetAssetTypeHints
{
    /// <summary>Counts every original record in the current catalog, including duplicate filenames.</summary>
    /// <param name="entries">The source's unchanged catalog objects, without filtered visibility or export checks.</param>
    /// <returns>Options for present kinds in ordinal identifier order, with common localization keys.</returns>
    /// <exception cref="ArgumentNullException">The catalog sequence is null.</exception>
    public static IReadOnlyList<BrowserTypeFilterOption> CreateOptions(IEnumerable<CabinetCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.GroupBy(static entry => GetKindId(entry.OriginalPath), StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => new BrowserTypeFilterOption(group.Key, "Browser.AssetType." + group.Key, group.LongCount()))
            .ToArray();
    }

    /// <summary>Returns a stable shared display-kind identifier from the original filename suffix.</summary>
    /// <param name="originalPath">The unmodified cabinet filename; no file-system access occurs.</param>
    /// <returns>A shared kind identifier, or Other when the suffix supplies no recognized hint.</returns>
    /// <exception cref="ArgumentNullException">The original path is null.</exception>
    public static string GetKindId(string originalPath)
    {
        ArgumentNullException.ThrowIfNull(originalPath);
        return Path.GetExtension(originalPath).ToUpperInvariant() switch
        {
            ".WAV" or ".WAVE" or ".OGG" or ".MP3" or ".FLAC" or ".AIF" or ".AIFF" or ".WMA" or
                ".AAC" or ".M4A" => "Audio",
            ".VID" or ".MP4" or ".AVI" or ".MPG" or ".MPEG" or ".WMV" or ".BIK" or ".MOV" or ".WEBM" or
                ".M4V" or ".MKV" or ".ASF" or ".3GP" or ".3G2" => "Video",
            ".DDS" => "Texture",
            ".BMP" or ".PNG" or ".JPG" or ".JPEG" or ".GIF" or ".TIF" or ".TIFF" or
                ".TGA" or ".WEBP" or ".PBM" or ".PGM" or ".PPM" or ".QOI" or ".SBG" or ".SBA" => "Image",
            ".ASE" => "Model",
            ".CAB" or ".ZIP" or ".OMT" => "Archive",
            ".TXT" or ".INI" or ".CFG" or ".JSON" or ".XML" or ".CSV" or ".LOG" => "Text",
            _ => "Other"
        };
    }
}
