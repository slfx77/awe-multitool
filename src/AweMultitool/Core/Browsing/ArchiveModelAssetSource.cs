// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Runtime.CompilerServices;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Browsing;

/// <summary>Exposes authored companion paths while routing every read to an exact original catalog occurrence.</summary>
/// <remarks>This is a borrowed metadata projection, not a source owner. The caller retains its existing
/// browser lease until all primary and companion reads finish; disposing this view never disposes that source.</remarks>
internal sealed class ArchiveModelAssetSource : IAssetSource
{
    private readonly AssetBrowserCatalog _catalog;
    private readonly Func<AssetReference, Stream, Stream>? _observeRead;
    private readonly Dictionary<AssetReference, ArchiveCatalogEntry> _originals = [];
    private readonly Dictionary<AssetReference, AssetEntry> _projected = [];
    private readonly List<AssetEntry> _entries = [];
    private readonly Dictionary<AssetReference, AssetEntry> _unsupported = [];
    private readonly HashSet<AssetReference> _unsupportedReferences = [];
    private bool _disposed;

    /// <summary>Indexes bounded safe authored paths without extracting or reading any payload.</summary>
    /// <param name="catalog">The borrowed source catalog, whose original references remain authoritative.</param>
    /// <param name="cancellationToken">Cancels metadata traversal before a partial view is published.</param>
    /// <param name="observeRead">Optional owner of each admitted stream, recording bytes consumed by the same preparation.</param>
    /// <exception cref="NotSupportedException">Catalog size or retained path text exceeds the browser's limits.</exception>
    internal ArchiveModelAssetSource(AssetBrowserCatalog catalog, CancellationToken cancellationToken,
        Func<AssetReference, Stream, Stream>? observeRead = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _observeRead = observeRead;
        if (catalog.Catalog.Count > AssetBrowserCatalog.MaximumFolderEntries)
            throw new NotSupportedException("The model companion catalog exceeds 100,000 entries.");
        Id = catalog.Source.Id + "#model-companions=" + catalog.CatalogFingerprint;
        long characters = 0;
        foreach (var original in catalog.Catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path;
            try { path = AssetPath.Normalize(original.Reference.OccurrenceId is not null && original.OmtEntry is not null
                ? original.Reference.Path : original.OriginalPath); }
            catch (ArgumentException) { ExcludedPathCount++; continue; }
            if (path.Length == 0) { ExcludedPathCount++; continue; }
            characters += path.Length;
            if (characters > AssetBrowserCatalog.MaximumFolderPathCharacters)
                throw new NotSupportedException("The model companion catalog exceeds its retained path budget.");
            var reference = new AssetReference(Id, path, original.Index.ToString(CultureInfo.InvariantCulture));
            var entry = new AssetEntry(reference, original.Length, Provenance: original.Reference.ToString());
            _originals.Add(reference, original);
            _projected.Add(original.Reference, entry);
            _entries.Add(entry);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <inheritdoc />
    public string Id { get; }
    /// <inheritdoc />
    public string DisplayName => _catalog.DisplayName;
    /// <summary>Uses folder lookup rules or the Windows game's case-insensitive authored archive filenames.</summary>
    public StringComparer PathComparer => _catalog.IsFolder ? _catalog.Source.PathComparer : StringComparer.OrdinalIgnoreCase;
    /// <summary>The number of unsafe authored paths unavailable to source-relative companion resolution.</summary>
    internal int ExcludedPathCount { get; }

    /// <summary>Maps a selected original occurrence without interpreting an export-renamed path.</summary>
    /// <param name="reference">The original browser identity.</param>
    /// <returns>The exact projected item retained by this view.</returns>
    /// <exception cref="NotSupportedException">The selected original has no safe source-relative authored path.</exception>
    internal ModelSourceItem GetItem(AssetReference reference)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _catalog.GetEntry(reference);
        if (!_projected.TryGetValue(reference, out var entry))
            throw new NotSupportedException("The selected model's authored path cannot be resolved within its source.");
        return new ModelSourceItem(this, entry);
    }

    /// <summary>Maps a conversion primary or retains an unsafe authored path as an explicit per-item failure.</summary>
    /// <param name="reference">The exact original catalog identity, never a display or export filename.</param>
    /// <returns>A primary-only opaque mapping for unsafe paths; it is never enumerated as a companion.</returns>
    /// <remarks>The original reference and authored path remain provenance. The opaque path does not claim that
    /// the invalid authored filename was resolved, and opening it always reports the unsupported path.</remarks>
    internal ModelSourceItem GetConversionItem(AssetReference reference)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var original = _catalog.GetEntry(reference);
        if (_projected.TryGetValue(reference, out var entry)) return new ModelSourceItem(this, entry);
        if (!_unsupported.TryGetValue(reference, out entry))
        {
            var rejected = new AssetReference(Id, original.Reference.Path,
                "unsafe-record:" + original.Index.ToString(CultureInfo.InvariantCulture));
            entry = new AssetEntry(rejected, original.Length,
                Provenance: original.Reference + " | unsupported authored path: " + original.OriginalPath);
            _unsupported.Add(reference, entry);
            _unsupportedReferences.Add(rejected);
        }
        return new ModelSourceItem(this, entry);
    }

    /// <summary>Enumerates original-order metadata with exact occurrence tokens and no payload access.</summary>
    /// <param name="prefix">Optional source-relative directory, compared with the retained source's path rules.</param>
    /// <param name="cancellationToken">Cancels enumeration, including an empty source.</param>
    /// <returns>Original-order safe authored paths with distinct archive occurrences.</returns>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var directory = AssetPath.Normalize(prefix ?? string.Empty);
        foreach (var entry in _entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (AssetPath.IsWithin(entry.Reference.Path, directory, PathComparer)) yield return entry;
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Reads only an exact emitted reference through the still-retained original source.</summary>
    /// <param name="reference">The complete projected path and occurrence; a bare filename is never sufficient.</param>
    /// <param name="cancellationToken">The caller's source and preparation lifetime.</param>
    /// <returns>An original caller-owned stream, without staging or changing source ownership.</returns>
    /// <exception cref="IOException">The opened seekable payload no longer has its captured catalog length.</exception>
    /// <exception cref="AggregateException">Both admission and disposal of the rejected stream fail.</exception>
    public async ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_unsupportedReferences.Contains(reference))
            throw new NotSupportedException("The selected model's authored path cannot be resolved within its source.");
        if (!_originals.TryGetValue(reference, out var original))
            throw new ArgumentException("The reference is not an exact model companion occurrence.", nameof(reference));
        if (!original.CanRead) throw new NotSupportedException("The selected model companion exceeds archive read limits.");
        var input = await _catalog.OpenReadAsync(original.Reference, cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (input.CanSeek && input.Length != original.Length)
                throw new IOException("The model or companion length changed after catalog enumeration.");
            return _observeRead is null ? input : _observeRead(original.Reference, input);
        }
        catch (Exception failure)
        {
            try { await input.DisposeAsync().ConfigureAwait(false); }
            catch (Exception cleanupFailure) { throw new AggregateException(failure, cleanupFailure); }
            throw;
        }
    }

    /// <summary>Retires this view's admission only; the original source and already-open streams remain caller-owned.</summary>
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}
