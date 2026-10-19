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
    private ModelReadLifetime? _companionRead;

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

    /// <summary>Registers one outfit read under this existing operation cache without acquiring a source owner.</summary>
    /// <returns>A fresh lifetime whose failed handles remain reachable until parent-cache retirement succeeds.</returns>
    /// <exception cref="InvalidOperationException">This read already registered its explicit outfit lifetime.</exception>
    internal ModelReadLifetime CreateCompanionRead()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_companionRead is not null)
            throw new InvalidOperationException("This model read already owns an explicit outfit companion lifetime.");
        return _companionRead = new ModelReadLifetime();
    }

    /// <summary>Retires the explicit companion before releasing the operation's cache; failed handles remain retryable.</summary>
    /// <remarks>Dispose may be called again after an ordinary failure. The existing outer model-read lifetime retains
    /// this cache and the source lease, recording the cleanup failure independently of the original read failure.</remarks>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _images.Clear();
        _retainedBytes = 0;
        if (_companionRead is { } companion)
        {
            await companion.RetireAsync().ConfigureAwait(false);
            if (companion.UnretiredInput is not null || companion.UnretiredCache is not null)
                throw new IOException("Explicit outfit companion retirement remains pending: " + companion.CleanupFailure);
            _companionRead = null;
        }
    }
}
