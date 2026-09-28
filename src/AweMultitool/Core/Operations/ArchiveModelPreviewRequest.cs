// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one model occurrence and its retained companion catalog for portable preview preparation.</summary>
/// <remarks>The caller holds the browser lease through completion. Returned geometry and images are owned;
/// no preparation may reopen a temporary model or resolve companions outside this catalog.</remarks>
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
    internal ArchiveModelPreviewRequest(AssetBrowserCatalog source, AssetReference reference,
        bool includeCollision = false, IReadOnlyDictionary<string, string>? readerOptions = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(reference);
        Source = source;
        Reference = reference;
        IncludeCollision = includeCollision;
        ReaderOptions = ModelOptionBag.Copy(readerOptions);
    }

    /// <summary>The borrowed complete catalog used for every primary and companion read.</summary>
    internal AssetBrowserCatalog Source { get; }
    /// <summary>The original source and record identity supplied by the browser.</summary>
    internal AssetReference Reference { get; }
    /// <summary>The independent OMT collision-visibility option.</summary>
    internal bool IncludeCollision { get; }
    /// <summary>Immutable bounded reader options captured before worker execution.</summary>
    internal IReadOnlyDictionary<string, string> ReaderOptions { get; }
}
