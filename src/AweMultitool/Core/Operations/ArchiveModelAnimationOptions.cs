// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Maps explicit Files animation choices into the existing Granny reader options without reading payloads.</summary>
public static class ArchiveModelAnimationOptions
{
    private static readonly IReadOnlyDictionary<string, string> OwnOptions =
        GrannyConversionSelection.CaptureOptions(true, null, null);

    /// <summary>Identifies prepared Granny scenes whose reader supports explicit animation selection.</summary>
    /// <param name="sourceFormat">The prepared scene's machine format identifier, not a filename extension.</param>
    /// <returns>Whether the scene uses one of the two implemented Granny readers.</returns>
    public static bool IsApplicable(string? sourceFormat) => sourceFormat is "awt.grn" or "awt.gr2";

    /// <summary>Selects the model's own clips without inferring a neighboring animation.</summary>
    /// <returns>The immutable options consumed by both preview and conversion preparation.</returns>
    public static IReadOnlyDictionary<string, string> Own() => OwnOptions;

    /// <summary>Captures one original catalog occurrence through the model reader's authored-path projection.</summary>
    /// <param name="catalog">The catalog retained by the caller's existing source lease.</param>
    /// <param name="reference">The exact original record selected by the user, including its source identity.</param>
    /// <param name="cancellationToken">Cancels metadata projection before publishing the options.</param>
    /// <returns>Immutable source-root-relative path and occurrence options; no source ownership is acquired.</returns>
    /// <exception cref="ArgumentException">The reference is missing or belongs to another source.</exception>
    /// <exception cref="NotSupportedException">The selected record is unsafe, unreadable or not a Granny filename candidate.</exception>
    /// <remarks>The leading dot segment prevents a root filename from becoming a basename companion search.
    /// Extension admission is only a browsing hint; the existing reader validates the selected bytes and clips.</remarks>
    public static IReadOnlyDictionary<string, string> FromSource(AssetBrowserCatalog catalog,
        AssetReference reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = catalog.GetEntry(reference);
        if (!CanRead(entry) || !IsGrannyPath(entry.OriginalPath))
            throw new NotSupportedException("The selected animation is not a readable Granny catalog candidate.");
        var projection = new ArchiveModelAssetSource(catalog, cancellationToken);
        try
        {
            var item = projection.GetItem(reference);
            cancellationToken.ThrowIfCancellationRequested();
            return GrannyConversionSelection.CaptureOptions(null, "./" + item.Reference.Path,
                item.Reference.OccurrenceId);
        }
        finally
        {
            // Disposing the metadata projection performs no I/O and never retires the borrowed source.
            projection.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>Finds bounded original-order filename candidates without opening models or guessing a clip.</summary>
    /// <param name="catalog">The borrowed source metadata, including duplicate authored paths.</param>
    /// <param name="sourceFormat">The prepared model's machine format identifier, determining Granny generation.</param>
    /// <param name="query">A case-insensitive substring of the original authored relative path; empty includes all candidates.</param>
    /// <param name="limit">The positive maximum result count, at most 256.</param>
    /// <param name="cancellationToken">Cancels metadata traversal, including empty or unsupported sources.</param>
    /// <returns>Read-only original catalog records; equal paths remain distinct selectable occurrences.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The result limit is outside its supported bounds.</exception>
    /// <exception cref="NotSupportedException">The catalog exceeds the model companion metadata limits.</exception>
    /// <remarks>Unsupported scene formats produce no candidates. Results prove only safe metadata admission;
    /// actual compatibility, authored clips and malformed bytes are checked by the reader after selection.</remarks>
    public static IReadOnlyList<ArchiveCatalogEntry> FindCandidates(AssetBrowserCatalog catalog,
        string sourceFormat, string query, int limit = 50, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 256);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsApplicable(sourceFormat)) return Array.Empty<ArchiveCatalogEntry>();
        if (catalog.Catalog.Count > AssetBrowserCatalog.MaximumFolderEntries)
            throw new NotSupportedException("The model companion catalog exceeds 100,000 entries.");
        var extension = sourceFormat == "awt.grn" ? ".grn" : ".gr2";
        var matches = new List<ArchiveCatalogEntry>(limit);
        long characters = 0;
        foreach (var entry in catalog.Catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path;
            try { path = AssetPath.Normalize(entry.OriginalPath); }
            catch (ArgumentException) { continue; }
            characters += path.Length;
            if (characters > AssetBrowserCatalog.MaximumFolderPathCharacters)
                throw new NotSupportedException("The model companion catalog exceeds its retained path budget.");
            if (!CanRead(entry) || !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ||
                !entry.OriginalPath.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            matches.Add(entry);
            if (matches.Count == limit) break;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return matches.AsReadOnly();
    }

    /// <summary>Applies interactive stored and decoded byte budgets even to otherwise streamable loose files.</summary>
    /// <param name="entry">The original captured metadata, without reading its current contents.</param>
    /// <returns>Whether a nonempty payload can be admitted by the existing model operation.</returns>
    private static bool CanRead(ArchiveCatalogEntry entry) => entry.CanRead &&
        entry.Length is > 0 and <= ArchiveCatalogEntry.MaximumEntryBytes &&
        entry.StoredLength is >= 0 and <= ArchiveCatalogEntry.MaximumEntryBytes;

    /// <summary>Recognizes only the two Granny filename hints while leaving content validation to the reader.</summary>
    /// <param name="path">The original authored path, not a safe export rename.</param>
    /// <returns>Whether the name suggests a supported Granny generation.</returns>
    private static bool IsGrannyPath(string path) => path.EndsWith(".grn", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".gr2", StringComparison.OrdinalIgnoreCase);
}
