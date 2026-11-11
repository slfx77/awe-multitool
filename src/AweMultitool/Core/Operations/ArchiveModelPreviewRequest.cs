// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one model occurrence and its retained companion catalog for portable preview preparation.</summary>
/// <remarks>The caller holds the browser lease through completion. Returned geometry and images are owned;
/// sequential OMT preparation is bounded and retired before return, and companions stay inside this catalog.</remarks>
internal sealed class ArchiveModelPreviewRequest
{
    /// <summary>Retains the existing OMT shape call without changing collision-selection defaults.</summary>
    /// <param name="source">The caller-owned OMT source.</param>
    /// <param name="reference">The exact shape occurrence.</param>
    /// <param name="includeCollision">Whether to show unmaterialed collision geometry.</param>
    internal ArchiveModelPreviewRequest(OmtAssetSource source, AssetReference reference, bool includeCollision = false)
        : this(AssetBrowserCatalog.FromArchive(source), reference, includeCollision) { }

    /// <summary>Snapshots format options while borrowing the original folder or archive catalog.</summary>
    /// <param name="source">The catalog retained by the caller's source lease.</param>
    /// <param name="reference">The exact original occurrence, independent of its authored filename.</param>
    /// <param name="includeCollision">OMT collision visibility; false retains the existing default.</param>
    /// <param name="readerOptions">Explicit reader choices, including Granny animation selection; no clip is inferred.</param>
    /// <param name="omtDirectoryOrdinal">An embedded OMT shape's original all-entry ordinal; null permits only a sole shape.</param>
    /// <param name="expectedOmtDirectoryFingerprint">The optional captured directory hash, checked before preparing a selected shape.</param>
    /// <param name="readLifetime">Caller-retained read lifetime, required for an explicit outfit; unfinished readers remain reachable even when preparation throws.</param>
    /// <param name="initialAppearanceBinding">Internal verified initial actor role, checked against the actual standalone model read.</param>
    /// <param name="useInitialIdle">Whether only the qualified automatic clip may fall back to rest during this read.</param>
    internal ArchiveModelPreviewRequest(AssetBrowserCatalog source, AssetReference reference,
        bool includeCollision = false, IReadOnlyDictionary<string, string>? readerOptions = null,
        int? omtDirectoryOrdinal = null, string? expectedOmtDirectoryFingerprint = null,
        ModelReadLifetime? readLifetime = null, ModelIdleBinding? initialAppearanceBinding = null,
        bool useInitialIdle = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        Source = source;
        Reference = reference;
        IncludeCollision = includeCollision;
        ReaderOptions = ModelOptionBag.Copy(readerOptions);
        ReadLifetime = readLifetime;
        if (initialAppearanceBinding is not null && readLifetime is null)
            throw new ArgumentException("Automatic actor appearance requires a caller-retained read lifetime.", nameof(readLifetime));
        if (useInitialIdle && initialAppearanceBinding is null)
            throw new ArgumentException("Automatic idle selection requires its source-qualified binding.", nameof(useInitialIdle));
        InitialAppearanceBinding = initialAppearanceBinding;
        UseInitialIdle = useInitialIdle;
        if (ReaderOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption) && readLifetime is null)
        {
            throw new ArgumentException("Explicit outfit preview requires a caller-retained read lifetime.", nameof(readLifetime));
        }
        if (omtDirectoryOrdinal is < 0) throw new ArgumentOutOfRangeException(nameof(omtDirectoryOrdinal));
        if (expectedOmtDirectoryFingerprint is not null &&
            (expectedOmtDirectoryFingerprint.Length != 64 || expectedOmtDirectoryFingerprint.Any(static value => !Uri.IsHexDigit(value))))
            throw new ArgumentException("An OMT directory fingerprint must contain exactly 64 hexadecimal characters.", nameof(expectedOmtDirectoryFingerprint));
        OmtDirectoryOrdinal = omtDirectoryOrdinal;
        ExpectedOmtDirectoryFingerprint = expectedOmtDirectoryFingerprint;
    }

    /// <summary>The borrowed complete catalog used for every primary and companion read.</summary>
    internal AssetBrowserCatalog Source { get; }
    /// <summary>The original source and record identity supplied by the browser.</summary>
    internal AssetReference Reference { get; }
    /// <summary>The independent OMT collision-visibility option.</summary>
    internal bool IncludeCollision { get; }
    /// <summary>Immutable bounded reader options captured before worker execution.</summary>
    internal IReadOnlyDictionary<string, string> ReaderOptions { get; }
    /// <summary>The caller-reachable reader and cache state; failed retirement requires retaining the original source lease.</summary>
    internal ModelReadLifetime? ReadLifetime { get; }
    /// <summary>Source-qualified initial actor metadata, independent of explicit clip and outfit overrides.</summary>
    internal ModelIdleBinding? InitialAppearanceBinding { get; }
    /// <summary>Whether the selected clip is an optional qualified initial idle rather than an explicit user choice.</summary>
    internal bool UseInitialIdle { get; }
    /// <summary>The exact all-entry position inside the selected OMT container, independent of names and signed IDs.</summary>
    internal int? OmtDirectoryOrdinal { get; }
    /// <summary>The captured byte-exact directory identity required before preparing the selected occurrence.</summary>
    internal string? ExpectedOmtDirectoryFingerprint { get; }
}
