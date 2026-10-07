// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Resolves captured OMT shape identities to their original container streams under a borrowed folder lease.</summary>
/// <remarks>This adapter owns no source, session or payload. Its caller keeps the original source lease
/// through conversion and returned-resource retirement. Shape membership is registered before execution.</remarks>
internal sealed class CheckedModelConversionSource : IAssetSource
{
    private readonly IAssetSource _source;
    private readonly Dictionary<AssetReference, AssetReference> _shapes;
    private bool _disposed;

    /// <summary>Retains the caller's borrowed source without opening or acquiring another lifetime.</summary>
    /// <param name="source">The source already retained by the conversion caller.</param>
    internal CheckedModelConversionSource(IAssetSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _shapes = new(new AssetReferenceComparer(source.PathComparer));
    }

    /// <inheritdoc />
    public string Id => _source.Id;
    /// <inheritdoc />
    public string DisplayName => _source.DisplayName;
    /// <inheritdoc />
    public StringComparer PathComparer => _source.PathComparer;

    /// <summary>Registers an exact captured shape without changing the bytes supplied to the OMT reader.</summary>
    /// <param name="reference">The original container path and explicit shape ordinal token.</param>
    /// <exception cref="ArgumentException">The reference is foreign or is missing an occurrence.</exception>
    internal void RegisterShape(AssetReference reference)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(reference);
        if (!StringComparer.Ordinal.Equals(reference.SourceId, Id) || reference.OccurrenceId is null)
            throw new ArgumentException("A captured shape requires this source and an exact occurrence.", nameof(reference));
        _shapes.TryAdd(reference, new AssetReference(Id, reference.Path));
    }

    /// <summary>Delegates ordinary companion enumeration without inventing shape files or dropping original source metadata.</summary>
    /// <param name="prefix">The original relative folder.</param>
    /// <param name="cancellationToken">Cancels the borrowed enumeration.</param>
    /// <returns>Original entries understood by the retained underlying source.</returns>
    public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _source.EnumerateAsync(prefix, cancellationToken);
    }

    /// <summary>Opens an admitted shape's complete original container or an ordinary companion through the retained source.</summary>
    /// <param name="reference">The exact registered shape or original path-only identity.</param>
    /// <param name="cancellationToken">Cancels before opening and during underlying source admission.</param>
    /// <returns>A caller-owned stream which must retire before the original lease.</returns>
    /// <exception cref="ArgumentException">The reference has a foreign source or unregistered occurrence.</exception>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(reference);
        cancellationToken.ThrowIfCancellationRequested();
        if (!StringComparer.Ordinal.Equals(reference.SourceId, Id))
            throw new ArgumentException("The model reference belongs to another source.", nameof(reference));
        if (reference.OccurrenceId is null) return _source.OpenReadAsync(reference, cancellationToken);
        if (!_shapes.TryGetValue(reference, out var container))
            throw new ArgumentException("The shape occurrence was not captured for this conversion.", nameof(reference));
        return _source.OpenReadAsync(container, cancellationToken);
    }

    /// <summary>Closes only this adapter after readers retire; the original source remains caller-owned.</summary>
    /// <returns>An already completed retirement.</returns>
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}
