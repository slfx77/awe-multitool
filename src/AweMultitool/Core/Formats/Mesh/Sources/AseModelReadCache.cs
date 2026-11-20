// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Formats.Mesh.Conversion;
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
    private GrannyModelSourceTextures? _grannyTextures;
    private readonly List<Stream> _preflightInputs = [];
    private bool _memoryPlanAssigned;

    /// <summary>Creates the unchanged per-read companion cache.</summary>
    public AseModelReadCache() { }

    /// <summary>Shares immutable original-source admission bounds with the existing outfit child read.</summary>
    internal AseModelReadCache(GrannyPreviewMemoryPlan? memoryPlan)
    {
        PreviewMemoryPlan = memoryPlan;
        _memoryPlanAssigned = true;
    }

    /// <summary>The exact immutable original-source bounds for this admitted preview, or null for conservative admission.</summary>
    internal GrannyPreviewMemoryPlan? PreviewMemoryPlan { get; private set; }
    /// <summary>The exact loose Granny model and animation bounds admitted for an ordinary conversion.</summary>
    internal Gr2ConversionMemoryPreflight.SourcePlan? ConversionMemoryPlan { get; set; }
    /// <summary>The verified initial actor role, checked against already-read base bytes before outfit composition.</summary>
    internal ModelIdleBinding? InitialAppearanceBinding { get; init; }
    /// <summary>Only a source-qualified automatic clip may fall back to the actor's rest pose.</summary>
    internal bool UseInitialIdle { get; init; }
    /// <summary>Records a failed optional idle preflight so the same read prepares the complete actor at rest.</summary>
    internal bool InitialIdleUnavailable { get; set; }

    /// <summary>Assigns the completed original-source observation once, before any model payload preparation.</summary>
    internal void SetPreviewMemoryPlan(GrannyPreviewMemoryPlan? plan)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_memoryPlanAssigned) throw new InvalidOperationException("This read already captured its preview memory plan.");
        PreviewMemoryPlan = plan;
        _memoryPlanAssigned = true;
    }

    /// <summary>Retains each header or animation cursor before reading so failed cleanup remains on the caller's existing lifetime.</summary>
    internal void RetainPreflightInput(Stream input)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _preflightInputs.Add(input);
    }

    /// <summary>Retains the existing Granny texture resolver so failed disposal can be retried with this read.</summary>
    internal void RetainGrannyTextures(GrannyModelSourceTextures textures)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_grannyTextures is not null) throw new InvalidOperationException("This read already owns its Granny textures.");
        _grannyTextures = textures;
    }

    /// <summary>Returns a cached encoded image or copies one bounded companion stream owned by this read cache.</summary>
    /// <remarks>Successful cleanup is immediate; failed cleanup remains reachable through cache retirement.
    /// A cleanup failure does not replace an existing read or cancellation failure.</remarks>
    internal SceneImage ReadImage(ModelSourceItem item, SceneImageOrigin origin, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_images.TryGetValue(item.Reference, out var image)) return image;
        var input = item.OpenReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
        _preflightInputs.Add(input);
        Exception? readFailure = null;
        try
        {
            var bytes = AseModelSourceReader.ReadBytes(input, checked(MaximumCompanionBytes - (int)_retainedBytes), cancellationToken);
            var container = Path.GetExtension(item.Reference.Path).TrimStart('.').ToLowerInvariant();
            if (bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            {
                container = "png";
            }
            if (container.Length == 0)
            {
                container = "unknown";
            }
            image = new SceneImage(Path.GetFileName(item.Reference.Path), new SceneImageSource(container,
                new SceneTextureDescriptor(), new SceneImagePayload(container, bytes),
                new SceneSourceLocation(item.Reference.SourceId, assetReference: item.Reference), origin: origin));
            _images.Add(item.Reference, image);
            _retainedBytes += bytes.Length;
            return image;
        }
        catch (Exception failure)
        {
            readFailure = failure;
            throw;
        }
        finally
        {
            try
            {
                input.Dispose();
                var index = _preflightInputs.FindIndex(retained => ReferenceEquals(retained, input));
                if (index >= 0)
                {
                    _preflightInputs.RemoveAt(index);
                }
            }
            catch (Exception failure) when (readFailure is not null &&
                failure is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // Preserve the original read/cancellation failure. The existing cache retirement
                // loop retains this input until its cleanup succeeds, including failed retries.
            }
        }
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
        List<Exception>? failures = null;
        if (_grannyTextures is { } textures)
        {
            try { textures.Dispose(); _grannyTextures = null; }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            { (failures ??= []).Add(error); }
        }
        if (_companionRead is { } companion)
        {
            await companion.RetireAsync().ConfigureAwait(false);
            if (companion.UnretiredInput is not null || companion.UnretiredCache is not null)
                (failures ??= []).Add(new IOException("Explicit outfit companion retirement remains pending: " + companion.CleanupFailure));
            else _companionRead = null;
        }
        // Header cursors are independent of the completed child read. Retire healthy cursors even if another
        // cursor or child remains pending; only failed handles remain reachable for the caller's next retry.
        for (var index = 0; index < _preflightInputs.Count;)
        {
            try
            {
                await _preflightInputs[index].DisposeAsync().ConfigureAwait(false);
                _preflightInputs.RemoveAt(index);
            }
            catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                (failures ??= []).Add(error);
                index++;
            }
        }
        if (failures is { Count: 1 }) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is not null) throw new AggregateException("Model companion and header retirement remain pending.", failures);
    }
}
