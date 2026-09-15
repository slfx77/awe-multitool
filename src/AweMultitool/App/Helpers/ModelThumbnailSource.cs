using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Prepares AWE model artwork for the shared bounded gallery and native persistent-thumbnail producer.</summary>
/// <remarks>The caller retains its source lease through loader/source retirement. Every preparation owns
/// separate resolver contexts, released after that preparation instead of accumulating their unbounded
/// internal payload caches across gallery entries. The shared loader supplies the bounded queue and
/// session image cache. Only exact self-contained GLB inputs currently have persistent content identities;
/// other formats use the same native renderer with session-only caching until companion manifests exist.</remarks>
internal sealed class ModelThumbnailSource : IAsyncDisposable
{
    private const long Mebibyte = 1024L * 1024;
    private const int MaximumPixels = 2048;
    /// <summary>Changes whenever native renderer, import, framing or fixed appearance behavior changes produced pixels.</summary>
    private const string Recipe = "awt-native-model-thumbnail-full-rest-isometric-v1";
    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private readonly string _root;
    private readonly BrowserSnapshot? _snapshot;
    private readonly NativeSceneThumbnailProducer _producer;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _stopping;
    private bool _disposed;

    /// <summary>Retains source identity and the common cache without acquiring a lease, scanning files or creating a graphics device.</summary>
    /// <param name="root">The installed source root used by the existing game texture resolvers.</param>
    /// <param name="cache">The window's shared per-application thumbnail cache, or null for session-only artwork.</param>
    /// <param name="snapshot">The caller-retained Explore snapshot, or null for an independently opened source.</param>
    internal ModelThumbnailSource(string root, ApplicationThumbnailCache? cache, BrowserSnapshot? snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
        _snapshot = snapshot;
        _producer = new NativeSceneThumbnailProducer(cache);
    }

    /// <summary>Synchronously produces one static image on the existing shared thumbnail worker.</summary>
    /// <param name="request">The immutable model occurrence and preparation choices, independent of mutable UI selection.</param>
    /// <param name="pixels">The square output size in device pixels, at most 2048.</param>
    /// <param name="cancellationToken">The worker/source cancellation token.</param>
    /// <returns>Owned RGBA artwork, or null when the model has no admitted native geometry.</returns>
    /// <exception cref="OperationCanceledException">The worker or source was retired.</exception>
    /// <exception cref="ObjectDisposedException">Source retirement has begun.</exception>
    /// <remarks>Call only on a background worker. Native capture, acquisition and cleanup never require
    /// UI dispatch; failures retain their original source/native context for the loader's failure handling.</remarks>
    internal DecodedImage? Produce(ModelPreviewRequest request, int pixels, CancellationToken cancellationToken) =>
        ProduceAsync(request, pixels, cancellationToken).ConfigureAwait(false).GetAwaiter().GetResult();

    /// <summary>Stops new preparations, drains active capture and releases the shared native producer.</summary>
    /// <returns>Completion after native retirement, including any preserved cleanup failure.</returns>
    /// <remarks>No source lease is owned outside a capture factory. The caller releases its retained
    /// snapshot only after the shared loader and this source have both completed retirement.</remarks>
    public async ValueTask DisposeAsync()
    {
        _stopping = true;
        // Retirement must drain the active capture even after its source has been canceled.
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            await _producer.DisposeAsync().ConfigureAwait(false);
            _disposed = true;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Serializes private reader state and passes an owning source factory to native capture only after admission.</summary>
    /// <param name="request">The exact model and source options to prepare.</param>
    /// <param name="pixels">The bounded output edge.</param>
    /// <param name="cancellationToken">The caller's worker lifetime, linked with the retained snapshot when applicable.</param>
    /// <returns>Complete native pixels or an explicit unsupported-model result.</returns>
    private async Task<DecodedImage?> ProduceAsync(ModelPreviewRequest request, int pixels, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (pixels is <= 0 or > MaximumPixels) throw new ArgumentOutOfRangeException(nameof(pixels));
        ObjectDisposedException.ThrowIf(_stopping, this);
        using var linked = _snapshot is null ? null :
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _snapshot.CancellationToken);
        var token = linked?.Token ?? cancellationToken;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            token.ThrowIfCancellationRequested();
            var prepared = Prepare(request, token);
            var scene = Admit(prepared, token);
            if (scene is null) return null;
            var key = CreateKey(request, prepared, pixels);
            var capture = CreateCaptureRequest(pixels);
            return await _producer.GetAsync(key, captureToken => AcquireAsync(scene, captureToken), capture, token)
                .ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Scopes existing mutable texture and companion caches to this one preparation, never to a UI resolver or the whole gallery.</summary>
    /// <param name="request">The model whose source determines which private contexts are necessary.</param>
    /// <param name="token">Cancellation checked before construction and by the shared preparation entry point.</param>
    /// <returns>Completed source-independent model data, with no retained resolver context.</returns>
    private ModelPreviewPreparation Prepare(ModelPreviewRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var textures = request.Source == ModelSource.Ase ? new GameTextureLibrary(_root) : null;
        var grannyTextures = request.Source is ModelSource.Granny1 or ModelSource.Granny2 ? new GrannyTextureLibrary(_root) : null;
        var companions = request.Source == ModelSource.Ase
            ? new AseCompanionIndex(Path.GetDirectoryName(Path.GetFullPath(request.Path))!, AseClassTable.Default) : null;
        return ModelPreviewBuilder.Prepare(request with { PrepareNativeGlb = true }, textures, grannyTextures, companions, token);
    }

    /// <summary>Uses the same complete model and imported-GLB capability admission as the real native Models preview.</summary>
    /// <param name="prepared">The source-independent preparation returned by existing readers.</param>
    /// <param name="token">Cancellation during normalized conversion and material/pose admission.</param>
    /// <returns>The original imported scene or faithfully adapted application scene; null means unsupported content.</returns>
    private static SceneDocument? Admit(ModelPreviewPreparation prepared, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (prepared.SharedScene is { } imported)
        {
            if (!NativeGlbAdmission.TryAdmit(imported, null, false, out _, token)) return null;
            try { NativeCapture.ValidateImportedMaterials(imported, null, token); }
            catch (NotSupportedException) { token.ThrowIfCancellationRequested(); return null; }
            return imported;
        }
        if (prepared.Document is { } document && NativeModelPreviewAdmission.TryAdapt(document, out var scene, out _, token)) return scene;
        token.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>Acquires a fresh capture-specific source lease only inside the invoked native input factory.</summary>
    /// <param name="scene">The completed immutable scene retained through native preparation and rendering.</param>
    /// <param name="token">The linked source/capture cancellation token.</param>
    /// <returns>An input transferring its lease to the native owner after successful construction.</returns>
    private async Task<NativeSceneInput> AcquireAsync(SceneDocument scene, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        BrowserLease? lease = null;
        try
        {
            lease = _snapshot?.AcquireLease();
            token.ThrowIfCancellationRequested();
            return new NativeSceneInput(scene, scene.DefaultSceneIndex, lease);
        }
        catch (Exception failure)
        {
            if (lease is not null)
            {
                try { await lease.DisposeAsync().ConfigureAwait(false); }
                catch (Exception cleanup) { throw new AggregateException("Model thumbnail acquisition and source cleanup both failed.", failure, cleanup); }
            }
            token.ThrowIfCancellationRequested();
            throw;
        }
    }

    /// <summary>Creates transparent, full-model, rest-pose isometric artwork with the native preview's fixed lighting.</summary>
    /// <param name="pixels">The admitted square output edge.</param>
    /// <returns>The complete versioned pixel recipe, with explicit native payload limits.</returns>
    private static NativeSceneCaptureRequest CreateCaptureRequest(int pixels)
    {
        var appearance = new NativeSceneAppearance(new CameraPose(new(0, 0, -5), Vector3.UnitZ, Vector3.UnitY),
            CameraLens.Orthographic(2, .01f, 100), new Vector3(.04f), Vector3.UnitY, 1, Vector3.One);
        return new NativeSceneCaptureRequest(pixels, pixels, appearance)
        {
            BackgroundAlpha = 0,
            ClipIndex = null,
            TimeSeconds = 0,
            LoopClip = false,
            FrameCamera = FrameFullModel,
            Preparation = new NativeScenePreparationOptions(256 * Mebibyte, 16 * (int)Mebibyte, 256 * Mebibyte),
            Limits = new NativeSceneLimits(256 * (ulong)Mebibyte, 512 * (ulong)Mebibyte, 32 * (ulong)Mebibyte),
            MaximumTargetBytes = 32 * Mebibyte,
            MaximumReadbackBytes = 64 * Mebibyte
        };
    }

    /// <summary>Uses the shared portrait camera's explicit full-model fallback, without inventing a face anchor or idle binding.</summary>
    /// <param name="bounds">The actual rest-pose framing bounds produced by native capture.</param>
    /// <param name="aspect">The physical output aspect ratio.</param>
    /// <returns>A Y-up orthographic isometric camera facing the model's explicit -Z front.</returns>
    /// <exception cref="InvalidDataException">No frameable indexed geometry remains.</exception>
    private static CameraFrame FrameFullModel(Bounds3? bounds, float aspect) =>
        PortraitFraming.Create(bounds ?? throw new InvalidDataException("The native model has no frameable indexed geometry."),
            -Vector3.UnitZ, Vector3.UnitY, aspect, .01, region: null);

    /// <summary>Builds bounded persistent identity only when exact self-contained source bytes were retained and fingerprinted.</summary>
    /// <param name="request">Invariant model source/occurrence and preparation choices.</param>
    /// <param name="prepared">Same-read GLB fingerprint; missing companion coverage disables persistence.</param>
    /// <param name="pixels">The output size included with the static camera/appearance recipe.</param>
    /// <returns>A complete key, or null for non-GLB and unrepresentable identity inputs.</returns>
    private ThumbnailCacheKey? CreateKey(ModelPreviewRequest request, ModelPreviewPreparation prepared, int pixels)
    {
        if (request.Source != ModelSource.Glb || prepared.SourceGlbSha256.Length != 32) return null;
        string[] fields = [Recipe, NativeModelPreviewAdmission.Profile, _snapshot?.Source.Id ?? _root,
            Path.GetFullPath(request.Path), request.AnimationPath is { } clip ? Path.GetFullPath(clip) : "",
            "companions:self-contained-glb", "front:-Z;up:+Y;full-model;rest:0;transparent;light:+Y,1;ambient:1;region:none"];
        try
        {
            long length = 128;
            foreach (var field in fields) length += 5L + IdentityEncoding.GetByteCount(field);
            if (length > ThumbnailCacheKey.MaximumIdentityBytes) return null;
            using var identity = new MemoryStream((int)length);
            using (var writer = new BinaryWriter(identity, IdentityEncoding, leaveOpen: true))
            {
                foreach (var field in fields) writer.Write(field);
                writer.Write((int)request.Source);
                writer.Write(request.ChunkId);
                writer.Write(request.IncludeCollision);
                writer.Write(request.AnimateOwnAnimation);
                writer.Write(pixels);
                writer.Write(prepared.SourceGlbSha256.Span);
            }
            return new ThumbnailCacheKey(identity.GetBuffer().AsSpan(0, checked((int)identity.Length)));
        }
        catch (EncoderFallbackException) { return null; }
    }
}
