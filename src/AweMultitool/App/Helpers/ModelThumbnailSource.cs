using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Prepares AWE model artwork for the shared bounded gallery and native persistent-thumbnail producer.</summary>
/// <remarks>The caller retains its source lease through loader/source retirement. Every preparation owns
/// separate resolver contexts, released after that preparation instead of accumulating their unbounded
/// internal payload caches across gallery entries. The shared loader supplies the bounded queue and
/// session image cache. The portable builder fingerprints the same primary and companion bytes it parses;
/// preparations exceeding the bounded identity profile retain session-only caching.</remarks>
internal sealed class ModelThumbnailSource : IAsyncDisposable
{
    private const long Mebibyte = 1024L * 1024;
    private const int MaximumPixels = 2048;
    /// <summary>Versions application import, default-scene selection, framing and fixed appearance; shared capture versions renderer pixels.</summary>
    private const string Recipe = "awt-native-model-thumbnail-explicit-first-clip-idle-face-native-metadata-omt-reads-default-scene-v12";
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
    /// <returns>Owned RGBA artwork and source warnings, or diagnostic-only content when native geometry is unavailable.</returns>
    /// <exception cref="OperationCanceledException">The worker or source was retired.</exception>
    /// <exception cref="ObjectDisposedException">Source retirement has begun.</exception>
    /// <remarks>Call only on a background worker. Native capture, acquisition and cleanup never require
    /// UI dispatch; failures retain their original source/native context for the loader's failure handling.</remarks>
    internal ThumbnailContent? Produce(ModelPreviewRequest request, int pixels, CancellationToken cancellationToken) =>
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
    /// <returns>Complete native pixels with current source warnings, or an explicit unsupported-model result.</returns>
    private async Task<ThumbnailContent?> ProduceAsync(ModelPreviewRequest request, int pixels, CancellationToken cancellationToken)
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
            var prepared = ModelPreviewBuilder.PrepareThumbnail(request, _snapshot is null ? null : _root, token);
            var scene = Admit(prepared.Model, out var sceneIndex, out var reason, token);
            if (scene is null)
            {
                token.ThrowIfCancellationRequested();
                var diagnostics = prepared.Model.SharedScene?.Diagnostics ?? prepared.Model.Document?.Diagnostics;
                IEnumerable<DocumentText> messages = diagnostics?.Select(static diagnostic => diagnostic.Message) ?? [];
                if (reason is not null) messages = messages.Prepend(DocumentText.Raw(reason));
                return new ThumbnailContent(null, messages);
            }
            var key = CreateKey(request, prepared, sceneIndex, pixels);
            GrnPortraitBinding? portrait = null;
            if (prepared.IdleBinding is not null)
                portrait = prepared.Model.Document is { } model
                    ? GrnPortraitBinding.TryCreate(model, scene) : GrnPortraitBinding.TryCreate(scene);
            var capture = CreateCaptureRequest(pixels, scene, prepared.Animation, portrait);
            var image = await _producer.GetAsync(key, captureToken => AcquireAsync(scene, sceneIndex, captureToken), capture, token)
                .ConfigureAwait(false);
            return new ThumbnailContent(image, PoseMessages(prepared, portrait is not null)
                .Concat(scene.Diagnostics.Select(static diagnostic => diagnostic.Message)));
        }
        finally { _gate.Release(); }
    }

    /// <summary>Uses the same complete model and imported-GLB capability admission as the real native Models preview.</summary>
    /// <param name="prepared">The source-independent preparation returned by existing readers.</param>
    /// <param name="sceneIndex">The original default ordinal admitted for capture without changing the retained scenes.</param>
    /// <param name="reason">The existing import, pose or material limitation, without translating or replacing its text.</param>
    /// <param name="token">Cancellation during normalized conversion and material/pose admission.</param>
    /// <returns>The original imported scene or faithfully adapted application scene; null means unsupported content.</returns>
    private static ModelDocument? Admit(ModelPreviewPreparation prepared, out int sceneIndex, out string? reason,
        CancellationToken token)
    {
        if (!NativeModelThumbnailAdmission.TryAdmit(prepared, out var scene, out sceneIndex, out reason, token)) return null;
        if (prepared.SharedScene is not null)
        {
            try { NativeCapture.ValidateImportedMaterials(scene, sceneIndex, token); }
            catch (NotSupportedException failure)
            {
                token.ThrowIfCancellationRequested();
                reason = failure.Message;
                return null;
            }
        }
        token.ThrowIfCancellationRequested();
        return scene;
    }

    /// <summary>Acquires a fresh capture-specific source lease only inside the invoked native input factory.</summary>
    /// <param name="scene">The completed immutable scene retained through native preparation and rendering.</param>
    /// <param name="sceneIndex">The exact default ordinal selected by thumbnail admission.</param>
    /// <param name="token">The linked source/capture cancellation token.</param>
    /// <returns>An input transferring its lease to the native owner after successful construction.</returns>
    private async Task<NativeSceneInput> AcquireAsync(ModelDocument scene, int sceneIndex, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        BrowserLease? lease = null;
        try
        {
            lease = _snapshot?.AcquireLease();
            token.ThrowIfCancellationRequested();
            return new NativeSceneInput(scene, sceneIndex, lease);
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

    /// <summary>Creates transparent artwork at the selected first clip or rest, with a verified face region when available.</summary>
    /// <param name="pixels">The admitted square output edge.</param>
    /// <param name="scene">The exact normalized document used by the capture and optional anatomical binding.</param>
    /// <param name="animation">The exact first clip selected by the prepared source, independently of verified idle provenance.</param>
    /// <param name="portrait">An optional source-resolved facial and shoulder binding for that exact scene.</param>
    /// <returns>The complete versioned pixel recipe, with explicit native payload limits.</returns>
    private static NativeSceneCaptureRequest CreateCaptureRequest(int pixels, ModelDocument scene, ModelThumbnailAnimation? animation,
        GrnPortraitBinding? portrait)
    {
        if (animation is not null && (animation.ClipCount != scene.Animations.Count ||
            (uint)animation.ClipIndex >= (uint)scene.Animations.Count || scene.Animations[animation.ClipIndex].Name != animation.Name))
            throw new InvalidDataException("The thumbnail animation selection does not match its prepared scene.");
        (PortraitRegion Region, Vector3 Facing, Vector3 Up)? measured = null;
        var appearance = new NativeSceneAppearance(new CameraPose(new(0, 0, -5), Vector3.UnitZ, Vector3.UnitY),
            CameraLens.Orthographic(2, .01f, 100), new Vector3(.04f), Vector3.UnitY, 1, Vector3.One);
        return new NativeSceneCaptureRequest(pixels, pixels, appearance)
        {
            BackgroundAlpha = 0,
            ClipIndex = animation?.ClipIndex,
            TimeSeconds = 0,
            LoopClip = false,
            MeasureBounds = portrait is null ? null : (pose, token) =>
            {
                measured = portrait.MeasureFrame(pose, token);
                return new ScenePresentationWorkspace(scene, pose.SceneIndex, token).MeasurePreviewBounds(pose, token);
            },
            FrameCamera = (bounds, aspect) => measured is { } region
                ? PortraitFraming.Create(bounds ?? throw new InvalidDataException("The actor has no frameable geometry."),
                    region.Facing, region.Up, aspect, .01, region.Region)
                : FrameFullModel(bounds, aspect),
            Preparation = new NativeScenePreparationOptions(256 * Mebibyte, 16 * (int)Mebibyte, 256 * Mebibyte),
            Limits = new NativeSceneLimits(256 * (ulong)Mebibyte, 512 * (ulong)Mebibyte, 32 * (ulong)Mebibyte),
            MaximumTargetBytes = 32 * Mebibyte,
            MaximumReadbackBytes = 64 * Mebibyte
        };
    }

    /// <summary>Uses the shared portrait camera's full-model fallback over the sampled pose without inventing a face anchor.</summary>
    /// <param name="bounds">The actual selected-pose framing bounds produced by native capture.</param>
    /// <param name="aspect">The physical output aspect ratio.</param>
    /// <returns>A Y-up orthographic isometric camera facing the model's explicit -Z front.</returns>
    /// <exception cref="InvalidDataException">No frameable indexed geometry remains.</exception>
    private static CameraFrame FrameFullModel(Bounds3? bounds, float aspect) =>
        PortraitFraming.Create(bounds ?? throw new InvalidDataException("The native model has no frameable indexed geometry."),
            -Vector3.UnitZ, Vector3.UnitY, aspect, .01, region: null);

    /// <summary>Publishes the actual sampled pose and crop with the pixels, including bounded live-localizable registration evidence.</summary>
    /// <param name="prepared">The source reads and idle outcome represented by the cache identity.</param>
    /// <param name="portrait">Whether the native capture uses the resolved facial region.</param>
    /// <returns>Immutable display expressions consumed by the existing shared thumbnail metadata lifecycle.</returns>
    private static IEnumerable<DocumentText> PoseMessages(ModelThumbnailPreparation prepared, bool portrait)
    {
        foreach (var message in prepared.PoseMessages()) yield return message;
        yield return DocumentText.Resource(portrait ? "Models.Thumbnail.FaceFraming" : "Models.Thumbnail.FullModelFraming");
    }

    /// <summary>Builds bounded persistent identity from exact primary/companion reads and the complete rendering recipe.</summary>
    /// <param name="request">Invariant model source/occurrence and preparation choices.</param>
    /// <param name="prepared">Same-read model and companion fingerprint; exceeding its bounds disables persistence.</param>
    /// <param name="sceneIndex">The exact authored scene whose sampled roots produce this artwork.</param>
    /// <param name="pixels">The output size included with the static camera/appearance recipe.</param>
    /// <returns>A complete key, or null for unavailable and unrepresentable identity inputs.</returns>
    private ThumbnailCacheKey? CreateKey(ModelPreviewRequest request, ModelThumbnailPreparation prepared, int sceneIndex, int pixels)
    {
        if (prepared.ContentHash is not { Length: 32 }) return null;
        string[] fields = [Recipe, NativeModelPreviewAdmission.Profile, _snapshot?.Source.Id ?? _root,
            Path.GetFullPath(request.Path), request.AnimationPath is { } clip ? Path.GetFullPath(clip) : "",
            prepared.IdleBinding?.Registration.File ?? "", prepared.IdleBinding?.Code ?? "",
            prepared.IdleBinding?.ExecutableSha256 ?? "", "companions:same-read-v1",
            request.Source switch
            {
                ModelSource.Ase => AweMultitool.Core.Formats.Mesh.Sources.AseModelAppearanceBuilder.Profile,
                ModelSource.Shape => AweMultitool.Core.Formats.Mesh.Sources.OmtModelAppearanceBuilder.Profile,
                ModelSource.Granny1 => AweMultitool.Core.Formats.Mesh.Sources.GrnModelAppearanceBuilder.Profile,
                ModelSource.Granny2 => AweMultitool.Core.Formats.Mesh.Sources.Gr2ModelAppearanceBuilder.Profile,
                _ => ""
            },
            "time:0;transparent;light:+Y,1;ambient:1;selected:first-source-clip;registered-idle:facial-axes-and-region;fallback:front:-Z,up:+Y,full-model"];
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
                writer.Write(request.OmtDirectoryOrdinal.HasValue);
                if (request.OmtDirectoryOrdinal is { } ordinal) writer.Write(ordinal);
                writer.Write(request.IncludeCollision);
                writer.Write(request.AnimateOwnAnimation);
                writer.Write(prepared.Animation is not null);
                if (prepared.Animation is { } animation)
                {
                    writer.Write(animation.ClipIndex);
                    writer.Write(animation.ClipCount);
                }
                writer.Write(sceneIndex);
                writer.Write(pixels);
                writer.Write(prepared.ContentHash);
            }
            return new ThumbnailCacheKey(identity.GetBuffer().AsSpan(0, checked((int)identity.Length)));
        }
        catch (EncoderFallbackException) { return null; }
    }
}
