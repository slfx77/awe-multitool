using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Media;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Classifies archive records for display filters without reading or validating their payloads.</summary>
/// <remarks>These hints neither claim decoder support nor restrict exports. OMT remains a mixed-resource archive.</remarks>
public static class ArchiveAssetTypeHints
{
    /// <summary>Identifies entries whose preview must retain companion access instead of materializing one isolated file.</summary>
    /// <param name="entry">The original catalog occurrence, without reading or validating its bytes.</param>
    /// <returns>Whether the existing model operation should probe this shape or filename hint.</returns>
    internal static bool RequiresModelCompanions(ArchiveCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.OmtEntry is { } omt ? omt.Type == OmtFile.ShapeType :
            Path.GetExtension(entry.OriginalPath).ToUpperInvariant() is ".ASE" or ".GRN" or ".GR2" or ".OMT";
    }

    /// <summary>Counts every original record in the current catalog, including duplicate filenames.</summary>
    /// <param name="entries">The source's unchanged catalog objects, without filtered visibility or export checks.</param>
    /// <returns>Options for present kinds in ordinal identifier order, with common localization keys.</returns>
    /// <exception cref="ArgumentNullException">The catalog sequence is null.</exception>
    public static IReadOnlyList<BrowserTypeFilterOption> CreateOptions(IEnumerable<ArchiveCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.GroupBy(GetKindId, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => new BrowserTypeFilterOption(group.Key, "Browser.AssetType." + group.Key, group.LongCount()))
            .ToArray();
    }

    /// <summary>Uses declared OMT chunk types before filename hints, preserving nameless audio and image entries.</summary>
    /// <param name="entry">The original catalog occurrence; no decoding or source reads occur.</param>
    /// <returns>A shared display-kind identifier; it does not assert decoder or renderer support.</returns>
    public static string GetKindId(ArchiveCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.OmtEntry?.Type switch
        {
            OmtFile.CanvasType => "Image",
            OmtFile.WaveType => "Audio",
            OmtFile.ShapeType => "Model",
            null => GetKindId(entry.OriginalPath),
            _ => "Other"
        };
    }

    /// <summary>Returns a stable shared display-kind identifier from the original filename suffix.</summary>
    /// <param name="originalPath">The unmodified archive filename; no file-system access occurs.</param>
    /// <returns>A shared kind identifier, or Other when the suffix supplies no recognized hint.</returns>
    /// <exception cref="ArgumentNullException">The original path is null.</exception>
    /// <remarks>Image and Texture hints also schedule bounded thumbnail requests; animated PNG names retain the Image kind.</remarks>
    public static string GetKindId(string originalPath)
    {
        ArgumentNullException.ThrowIfNull(originalPath);
        if (AudioCandidateFormats.IsAudioPath(originalPath)) return "Audio";
        return Path.GetExtension(originalPath).ToUpperInvariant() switch
        {
            ".VID" or ".MP4" or ".AVI" or ".MPG" or ".MPEG" or ".WMV" or ".BIK" or ".MOV" or ".WEBM" or
                ".M4V" or ".MKV" or ".ASF" or ".3GP" or ".3G2" => "Video",
            ".DDS" => "Texture",
            ".BMP" or ".PNG" or ".APNG" or ".JPG" or ".JPEG" or ".GIF" or ".TIF" or ".TIFF" or
                ".TGA" or ".WEBP" or ".PBM" or ".PGM" or ".PPM" or ".QOI" or ".SBG" or ".SBA" => "Image",
            ".ASE" or ".GRN" or ".GR2" or ".GLB" => "Model",
            ".CAB" or ".ZIP" or ".OMT" => "Archive",
            ".TXT" or ".INI" or ".CFG" or ".JSON" or ".XML" or ".CSV" or ".LOG" => "Text",
            _ => "Other"
        };
    }
}
