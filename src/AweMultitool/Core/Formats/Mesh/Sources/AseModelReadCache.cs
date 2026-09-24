// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains encoded companions once during a single read; it never acquires source ownership.</summary>
public sealed class AseModelReadCache : IModelReadCacheScope
{
    /// <summary>The aggregate encoded companion limit, excluding model geometry and writer working buffers.</summary>
    public const int MaximumCompanionBytes = 128 * 1024 * 1024;
    private readonly Dictionary<AssetReference, SceneImage> _images = [];
    private long _retainedBytes;
    private bool _disposed;

    /// <summary>Returns a previously owned encoded image or copies one bounded borrowed companion stream.</summary>
    internal SceneImage ReadImage(ModelSourceItem item, SceneImageOrigin origin, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_images.TryGetValue(item.Reference, out var image)) return image;
        using var input = item.OpenReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
        var bytes = AseModelSourceReader.ReadBytes(input, checked(MaximumCompanionBytes - (int)_retainedBytes), cancellationToken);
        var container = Path.GetExtension(item.Reference.Path).TrimStart('.').ToLowerInvariant();
        if (bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) container = "png";
        if (container.Length == 0) container = "unknown";
        image = new SceneImage(Path.GetFileName(item.Reference.Path), new SceneImageSource(container,
            new SceneTextureDescriptor(), new SceneImagePayload(container, bytes),
            new SceneSourceLocation(item.Reference.SourceId, assetReference: item.Reference), origin: origin));
        _images.Add(item.Reference, image);
        _retainedBytes += bytes.Length;
        return image;
    }

    /// <summary>Releases this scope's encoded-image references after all synchronous reader work has stopped.</summary>
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        _images.Clear();
        _retainedBytes = 0;
        return ValueTask.CompletedTask;
    }
}
