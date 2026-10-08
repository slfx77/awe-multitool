// SPDX-License-Identifier: 0BSD
using System.Runtime.CompilerServices;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Exposes one complete stamped OMT container while borrowing the browser's existing source lifetime.</summary>
internal sealed class OmtContainerModelSource : IAssetSource
{
    private readonly OmtAssetSource _source;
    private bool _disposed;

    /// <summary>Captures the original source identity and full extent without opening or owning its payload.</summary>
    internal OmtContainerModelSource(OmtAssetSource source)
    {
        _source = source;
        Entry = new AssetEntry(new AssetReference(source.Id + "#model-container", Path.GetFileName(source.SourcePath)),
            source.Length, Provenance: source.Id);
    }

    /// <summary>The complete original container item; shapes attach exact directory ordinals to this identity.</summary>
    internal AssetEntry Entry { get; }
    /// <inheritdoc />
    public string Id => Entry.Reference.SourceId;
    /// <inheritdoc />
    public string DisplayName => _source.DisplayName;
    /// <inheritdoc />
    public StringComparer PathComparer => StringComparer.Ordinal;

    /// <summary>Enumerates the original complete container without fabricating companion files from its raw chunks.</summary>
    public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (AssetPath.IsWithin(Entry.Reference.Path, AssetPath.Normalize(prefix ?? string.Empty), PathComparer))
            yield return Entry;
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Opens only the captured full-container identity through the original source's stamped admission.</summary>
    /// <exception cref="ArgumentException">The reference differs from the exact emitted container identity.</exception>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (reference != Entry.Reference)
            throw new ArgumentException("The reference is not this exact OMT container.", nameof(reference));
        return _source.OpenContainerReadAsync(cancellationToken);
    }

    /// <summary>Retires this projection without disposing the original source or independently admitted streams.</summary>
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}
