// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Formats.Mesh.Sources;

/// <summary>Uses the existing exact-occurrence catalog while observing each newly owned model cursor.</summary>
internal sealed class BfbbOutfitTestSource : IAssetSource
{
    private readonly GrannyModelSourceTestSource _catalog = new();
    private readonly Dictionary<AssetReference, byte[]> _bytes = [];

    /// <inheritdoc />
    public string Id => _catalog.Id;
    /// <inheritdoc />
    public string DisplayName => _catalog.DisplayName;
    /// <inheritdoc />
    public StringComparer PathComparer => _catalog.PathComparer;

    /// <summary>Whether the caller has retired the retained source owner.</summary>
    internal bool Disposed => _catalog.Disposed;

    /// <summary>Exact source occurrences and separately owned cursors in opening order.</summary>
    internal List<(AssetReference Reference, BfbbOutfitTestStream Stream)> Opened { get; } = [];

    /// <summary>The optional exact occurrence whose opened cursor fails retirement once.</summary>
    internal AssetReference? FailDisposalOf { get; set; }

    /// <summary>The optional exact occurrence whose payload read propagates the configured error.</summary>
    internal AssetReference? FailReadOf { get; set; }

    /// <summary>The original read-error instance; it is never substituted by the fixture.</summary>
    internal IOException? ReadFailure { get; set; }

    /// <summary>Registers complete immutable bytes under independently selectable occurrence metadata.</summary>
    internal AssetEntry Add(string path, byte[] bytes, string? occurrence = null)
    {
        var entry = _catalog.Add(path, bytes, occurrence);
        _bytes.Add(entry.Reference, bytes);
        return entry;
    }

    /// <summary>Delegates metadata-only path scoping to the existing source fixture.</summary>
    public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
        _catalog.EnumerateAsync(prefix, cancellationToken);

    /// <summary>Opens only the requested occurrence, transferring cursor ownership while retaining source ownership.</summary>
    public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Disposed, this);
        var stream = new BfbbOutfitTestStream(_bytes[reference], reference == FailDisposalOf ? 1 : 0,
            reference == FailReadOf ? ReadFailure : null);
        Opened.Add((reference, stream));
        return ValueTask.FromResult<Stream>(stream);
    }

    /// <summary>Retires only the retained owner; operation-owned cursors must already have retired independently.</summary>
    public ValueTask DisposeAsync() => _catalog.DisposeAsync();
}
