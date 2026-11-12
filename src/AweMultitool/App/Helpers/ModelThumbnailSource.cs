using System.Runtime.ExceptionServices;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Media;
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
    private const int MaximumPixels = 2048;
    /// <summary>Versions application import, default-scene selection, framing and fixed appearance; shared capture versions renderer pixels.</summary>
    private const string Recipe = "awt-native-model-thumbnail-eom-idle-head-region-v17";
    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private readonly string _root;
    private readonly BrowserSnapshot? _snapshot;
    private readonly NativeSceneThumbnailProducer _producer;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "This managed-only semaphore never exposes AvailableWaitHandle. Retaining it lets admitted requests, concurrent DisposeAsync callers and failed native-retirement retries release the same gate safely.")]
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _stopping;
    private bool _disposed;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "DisposeAsync retires this input after the native producer; a failed retirement preserves the owner for explicit retry.")]
    private MediaInputOwner? _failedAcquisition;
    private AssetBrowserCatalog? _outfitCatalog;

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
    /// <remarks>Leases are acquired only inside the invoked capture factory. A failed acquisition retains
    /// its exact ordered input for cleanup. The caller releases its snapshot only after the shared loader
    /// and this source have both completed retirement.</remarks>
    public async ValueTask DisposeAsync()
    {
        _stopping = true;
        // Retirement must drain the active capture even after its source has been canceled.
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            await _producer.DisposeAsync().ConfigureAwait(false);
            if (_failedAcquisition is { } input)
            {
                await input.DisposeAsync().ConfigureAwait(false);
                _failedAcquisition = null;
            }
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
            ArchiveModelPreviewRequest? sourceRequest = null;
            ModelThumbnailPreparation prepared;
            var initialActorCandidate = request.Source == ModelSource.Granny2 &&
                Gr2ModelIdleBinding.TryGetSourceEvidence(Path.GetRelativePath(_root, request.Path), out _, out _, out var profile) &&
                profile.Identity == Gr2ModelIdleBinding.BfbbProfile;
            if (request.BfbbOutfitSource is not null || request.BfbbOutfitOccurrence is not null || initialActorCandidate)
            {
                (sourceRequest, prepared) = await PrepareOutfitThumbnailAsync(request, token).ConfigureAwait(false);
            }
            else
            {
                prepared = ModelPreviewBuilder.PrepareThumbnail(request, _snapshot is null ? null : _root, token);
            }
            var scene = Admit(prepared.Model, out var sceneIndex, out var reason, token);
            if (scene is null)
            {
                token.ThrowIfCancellationRequested();
                var diagnostics = prepared.Model.SharedScene?.Diagnostics ?? prepared.Model.Document?.Diagnostics;
                IEnumerable<DocumentText> messages = diagnostics?.Select(static diagnostic => diagnostic.Message) ?? [];
                if (reason is not null) messages = messages.Prepend(DocumentText.Raw(reason));
                return new ThumbnailContent(null, messages);
            }
            var key = sourceRequest is null ? CreateKey(request, prepared, sceneIndex, pixels)
                : ArchiveModelThumbnailIdentity.Create(sourceRequest, prepared, sceneIndex, pixels);
            var portrait = ModelPortraitBinding.TryCreate(scene, token);
            if (prepared.Animation is { } animation && (animation.ClipCount != scene.Animations.Count ||
                (uint)animation.ClipIndex >= (uint)scene.Animations.Count || scene.Animations[animation.ClipIndex].Name != animation.Name))
                throw new InvalidDataException("The thumbnail animation selection does not match its prepared scene.");
            var capture = ModelPortraitCapture.CreateRequest(pixels, pixels, scene, prepared.Animation?.ClipIndex, portrait,
                isCharacter: prepared.IsCharacter);
            var image = await _producer.GetAsync(key, captureToken => AcquireAsync(scene, sceneIndex, captureToken), capture, token)
                .ConfigureAwait(false);
            return new ThumbnailContent(image, PoseMessages(prepared, ModelPortraitBinding.FramingCaption(scene, portrait is not null, token))
                .Concat(scene.Diagnostics.Select(static diagnostic => diagnostic.Message)));
        }
        finally { _gate.Release(); }
    }

    /// <summary>Prepares one selected outfit through the registered reader while borrowing this worker's exact source generation.</summary>
    /// <param name="request">Immutable source-relative outfit and explicit animation choices from the selected tile.</param>
    /// <param name="token">The worker token linked to the retained browser snapshot.</param>
    /// <returns>The exact operation request and owned preparation used together for native cache identity.</returns>
    /// <exception cref="NotSupportedException">The selection lacks the retained Granny 2 folder context.</exception>
    /// <exception cref="ModelSourceRetirementException">Unfinished reader/cache owners remain on this producer ahead of its loader's source lease.</exception>
    /// <remarks>The existing operation applies ModelWorkflow memory admission and observes every primary and companion read.
    /// It does not transfer an admission reservation to capture. A failed retirement stops new work until disposal succeeds.</remarks>
    private async Task<(ArchiveModelPreviewRequest Request, ModelThumbnailPreparation Prepared)> PrepareOutfitThumbnailAsync(
        ModelPreviewRequest request, CancellationToken token)
    {
        if (request.Source != ModelSource.Granny2 || _snapshot?.Source is not FolderAssetSource folder)
        {
            throw new NotSupportedException("Explicit outfit thumbnails require the retained Granny 2 folder source.");
        }
        var catalog = _outfitCatalog;
        if (catalog is null)
        {
            catalog = await AssetBrowserCatalog.CreateFolderAsync(folder, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            _outfitCatalog = catalog;
        }
        if (!ReferenceEquals(catalog.Source, folder))
        {
            throw new InvalidOperationException("The outfit thumbnail catalog belongs to a different source generation.");
        }
        var options = new Dictionary<string, string>(
            GrannyConversionSelection.CapturePhysicalSelection(_root, request.AnimateOwnAnimation, request.AnimationPath),
            StringComparer.Ordinal);
        // This thumbnail request's false flag denotes no explicit clip; its source-qualified initial idle may apply.
        if (!request.AnimateOwnAnimation && request.AnimationPath is null)
            options.Remove(GrannyModelSourceOptions.OwnAnimationOption);
        if (request.BfbbOutfitSource is { } outfit)
        {
            options.Add(GrannyModelSourceOptions.BfbbOutfitSourceOption, outfit);
        }
        if (request.BfbbOutfitOccurrence is { } occurrence)
        {
            options.Add(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption, occurrence);
        }
        var selected = ModelWorkflow.CreateFileInput(folder, _root, request.Path);
        var lifetime = new ModelReadLifetime();
        var sourceRequest = new ArchiveModelPreviewRequest(catalog, selected.Source.Reference,
            includeCollision: request.IncludeCollision, readerOptions: options, readLifetime: lifetime);
        Exception? preparationFailure = null;
        ModelThumbnailPreparation? prepared = null;
        try
        {
            prepared = await AweOperations.PrepareArchiveModelThumbnailAsync(sourceRequest, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception failure)
        {
            preparationFailure = failure;
        }
        var resources = new List<IAsyncDisposable>(2);
        if (lifetime.UnretiredInput is { } input) { resources.Add(input); }
        if (lifetime.UnretiredCache is { } cache) { resources.Add(cache); }
        if (resources.Count > 0)
        {
            var owner = new MediaInputOwner([.. resources]);
            _failedAcquisition = owner;
            try
            {
                await owner.DisposeAsync().ConfigureAwait(false);
                _failedAcquisition = null;
            }
            catch (Exception cleanup)
            {
                _stopping = true;
                throw new ModelSourceRetirementException("Explicit outfit thumbnail inputs could not be retired.",
                    owner, cleanup, preparationFailure);
            }
        }
        if (preparationFailure is not null) { ExceptionDispatchInfo.Capture(preparationFailure).Throw(); }
        if (prepared is null) { throw new InvalidOperationException("Explicit outfit thumbnail preparation returned no result."); }
        return (sourceRequest, prepared with { IsCharacter = prepared.IsCharacter || request.IsCharacter });
    }

    /// <summary>Uses the same complete model and imported-GLB capability admission as the real native Models preview.</summary>
    /// <param name="prepared">The source-independent preparation returned by existing readers.</param>
    /// <param name="sceneIndex">The original default ordinal admitted for capture without changing the retained scenes.</param>
    /// <param name="reason">The existing import, pose or material limitation, without translating or replacing its text.</param>
    /// <param name="token">Cancellation during normalized conversion and material/pose admission.</param>
    /// <returns>The original imported scene or faithfully adapted application scene; null means unsupported content.</returns>
    internal static ModelDocument? Admit(ModelPreviewPreparation prepared, out int sceneIndex, out string? reason,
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
        MediaInputOwner? inputOwner = null;
        try
        {
            var lease = _snapshot?.AcquireLease();
#pragma warning disable CA2000 // NativeSceneInput takes this owner; failed acquisition disposes it or retains it in _failedAcquisition for retry.
            if (lease is not null) inputOwner = new MediaInputOwner(lease);
#pragma warning restore CA2000
            token.ThrowIfCancellationRequested();
            return new NativeSceneInput(scene, sceneIndex, inputOwner);
        }
        catch (Exception failure)
        {
            if (inputOwner is not null)
            {
                try { await inputOwner.DisposeAsync().ConfigureAwait(false); }
                catch (Exception cleanup)
                {
                    _stopping = true;
                    _failedAcquisition = inputOwner;
                    throw new ModelSourceRetirementException("Model thumbnail acquisition and source cleanup both failed.",
                        inputOwner, cleanup, failure);
                }
            }
            throw;
        }
    }

    /// <summary>Publishes the actual sampled pose and crop with the pixels, including bounded live-localizable registration evidence.</summary>
    /// <param name="prepared">The source reads and idle outcome represented by the cache identity.</param>
    /// <param name="framingCaption">The resolved face, head-region or full-model display key.</param>
    /// <returns>Immutable display expressions consumed by the existing shared thumbnail metadata lifecycle.</returns>
    private static IEnumerable<DocumentText> PoseMessages(ModelThumbnailPreparation prepared, string framingCaption)
    {
        foreach (var message in prepared.PoseMessages()) yield return message;
        yield return DocumentText.Resource(framingCaption);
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
        string[] fields = [Recipe, PortraitFraming.RecipeVersion, NativeModelPreviewAdmission.Profile, _snapshot?.Source.Id ?? _root,
            Path.GetFullPath(request.Path), request.AnimationPath is { } clip ? Path.GetFullPath(clip) : "",
            prepared.IdleBinding?.AnimationPath ?? "", prepared.IdleBinding?.OwnerIdentity ?? "",
            prepared.IdleBinding?.ExecutableSha256 ?? "", "companions:same-read-v1",
            prepared.IsCharacter ? "role:character-facing-right" : "role:object-front-lower-left",
            request.Source switch
            {
                ModelSource.Ase => AweMultitool.Core.Formats.Mesh.Sources.AseModelAppearanceBuilder.Profile,
                ModelSource.Shape => AweMultitool.Core.Formats.Mesh.Sources.OmtModelAppearanceBuilder.Profile,
                ModelSource.Granny1 => AweMultitool.Core.Formats.Mesh.Sources.GrnModelAppearanceBuilder.Profile,
                ModelSource.Granny2 => AweMultitool.Core.Formats.Mesh.Sources.Gr2ModelAppearanceBuilder.Profile,
                _ => ""
            },
            "time:0;transparent;light:+Y,1;ambient:1;selected:first-source-clip;anatomy:gr1-authored-or-eom-indexed-head-or-gr2-winthorp-reporter;fallback:front:-Z,up:+Y,full-model"];
        if (prepared.Model.SharedScene is { } bfbbScene && BfbbPortraitBinding.IsCandidate(bfbbScene))
        {
            fields = [.. fields, BfbbPortraitBinding.Profile];
        }
        // Only qualified actors receive a new artwork identity; unrelated model cache keys stay unchanged.
        if (prepared.Model.SharedScene is { } scene && ModelSourceFacing.Resolve(scene) is not null)
        {
            fields = [.. fields, ModelSourceFacing.Profile, "role:character-facing-right;front:+Z,up:+Y;framing:qualified-region-or-full-model"];
        }
        // The EOM studio light changes only this source-qualified actor, including its prior cached artwork.
        if (prepared.Model.SharedScene is { } lightScene && ModelSourceFacing.ResolvePreviewLightDirection(lightScene) is not null)
        {
            fields = [.. fields, ModelSourceFacing.ThumbnailLightProfile];
        }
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
