// SPDX-License-Identifier: 0BSD
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Browsing;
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
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Adapts exact Files models to the existing shared offscreen renderer and persistent artwork cache.</summary>
/// <remarks>The caller's bounded worker serializes preparations and retains the catalog until disposal.
/// No UI dispatcher, interactive camera, playback clock or export selection is used.</remarks>
internal sealed class ArchiveModelThumbnailSource : IAsyncDisposable
{
    private readonly AssetBrowserCatalog _source;
    private readonly BrowserSnapshot? _snapshot;
    private readonly NativeSceneThumbnailProducer _capture;
    private bool _stopping;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "DisposeAsync retries the retained failed input owner before the caller releases its source lease.")]
    private MediaInputOwner? _failedPreparation;

    /// <summary>Borrows the worker's catalog and source snapshot without opening a graphics device or reading files.</summary>
    /// <param name="source">The exact catalog retained through worker and capture retirement.</param>
    /// <param name="cache">The existing application cache with its shared 512 MiB budget.</param>
    /// <param name="snapshot">The window snapshot, or null for an independently retained probe source.</param>
    internal ArchiveModelThumbnailSource(AssetBrowserCatalog source, ApplicationThumbnailCache? cache,
        BrowserSnapshot? snapshot)
    {
        _source = source;
        _snapshot = snapshot;
        _capture = new NativeSceneThumbnailProducer(cache);
    }

    /// <summary>Captures a source-default scene using verified portrait anatomy when available and exact companion reads in its cache identity.</summary>
    /// <param name="reference">The original loose file or archive occurrence.</param>
    /// <param name="pixels">The gallery's admitted square output extent.</param>
    /// <param name="token">The worker lifetime linked to source replacement.</param>
    /// <param name="requireActor">Requires supported actor anatomy instead of permitting generic prop framing.</param>
    /// <returns>Owned static pixels, or explicit unsupported-content diagnostics when no artwork is available.</returns>
    internal async Task<ThumbnailContent> ProduceAsync(AssetReference reference, int pixels, CancellationToken token,
        bool requireActor = false)
        => (await ProduceWithCacheResultAsync(reference, pixels, requireActor, token).ConfigureAwait(false)).Content;

    /// <summary>Returns prepared artwork and whether the persistent cache supplied its complete pixels.</summary>
    /// <param name="reference">The original loose file or archive occurrence.</param>
    /// <param name="pixels">The admitted square output extent.</param>
    /// <param name="requireActor">Requires supported actor anatomy instead of permitting generic prop framing.</param>
    /// <param name="token">The worker lifetime linked to source replacement.</param>
    /// <returns>Artwork and a cache-hit flag; unsupported content is never reported as a hit.</returns>
    internal async Task<(ThumbnailContent Content, bool CacheHit)> ProduceWithCacheResultAsync(
        AssetReference reference, int pixels, bool requireActor, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_stopping, this);
        var lifetime = new ModelReadLifetime();
        var request = new ArchiveModelPreviewRequest(_source, reference, readLifetime: lifetime);
        var prepared = await PrepareAsync(request, lifetime, token).ConfigureAwait(false);
        var scene = ModelThumbnailSource.Admit(prepared.Model, out var sceneIndex, out var reason, token);
        if (scene is null)
        {
            IEnumerable<DocumentText> messages = prepared.Model.SharedScene?.Diagnostics.Select(static value => value.Message) ?? [];
            if (reason is not null) messages = messages.Prepend(DocumentText.Raw(reason));
            return (new ThumbnailContent(null, messages), false);
        }
        SceneAnimationLayer[]? layers = null;
        if (prepared.Model.AnimationTimeline is { } timeline)
        {
            layers = new SceneAnimationLayer[timeline.Clips.Count];
            timeline.Sample(0, layers, token);
        }
        var portrait = requireActor ? ModelPortraitBinding.RequireCaptureBinding(scene, token)
            : ModelPortraitBinding.TryCreate(scene, token);
        var capture = ModelPortraitCapture.CreateRequest(pixels, pixels, scene, layers is null ? prepared.Animation?.ClipIndex : null,
            portrait, animationLayers: layers, isCharacter: prepared.IsCharacter);
        var key = ArchiveModelThumbnailIdentity.Create(request, prepared, sceneIndex, pixels);
        var acquired = false;
        var image = await _capture.GetAsync(key, captureToken =>
        {
            // Shared invokes this factory only when valid stored artwork could not satisfy the request.
            acquired = true;
            return AcquireAsync(scene, sceneIndex, captureToken);
        }, capture, token)
            .ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (new ThumbnailContent(image), !acquired);
    }

    /// <summary>Keeps unsuccessful reader retirement on this worker until its original source lease may retire.</summary>
    private async Task<ModelThumbnailPreparation> PrepareAsync(ArchiveModelPreviewRequest request,
        ModelReadLifetime lifetime, CancellationToken token)
    {
        Exception? failure = null;
        ModelThumbnailPreparation? prepared = null;
        try { prepared = await AweOperations.PrepareArchiveModelThumbnailAsync(request, token).ConfigureAwait(false); }
        catch (Exception error) { failure = error; }
        var resources = new List<IAsyncDisposable>(2);
        if (lifetime.UnretiredInput is { } input) resources.Add(input);
        if (lifetime.UnretiredCache is { } cache) resources.Add(cache);
        if (resources.Count > 0)
        {
            var owner = new MediaInputOwner([.. resources]);
            _failedPreparation = owner;
            try
            {
                await owner.DisposeAsync().ConfigureAwait(false);
                _failedPreparation = null;
            }
            catch (Exception cleanup)
            {
                _stopping = true;
                throw new ModelSourceRetirementException("Files model thumbnail inputs could not be retired.", owner, cleanup, failure);
            }
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        token.ThrowIfCancellationRequested();
        return prepared ?? throw new InvalidOperationException("Files model thumbnail preparation returned no result.");
    }

    /// <summary>Retains the source independently while the shared capture owns native work, including failed retirement.</summary>
    /// <param name="scene">The fully owned normalized scene used for these pixels.</param>
    /// <param name="sceneIndex">The unchanged source-default scene ordinal.</param>
    /// <param name="token">The capture's current cancellation token.</param>
    /// <returns>A native input that owns its newly acquired source lease.</returns>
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
                catch (Exception cleanup)
                {
                    throw new AggregateException("Files thumbnail acquisition and source cleanup both failed.", failure, cleanup);
                }
            }
            throw;
        }
    }

    /// <summary>Drains and releases native capture after the caller has drained its thumbnail worker.</summary>
    /// <returns>Completion after all capture resources retire; cleanup failures remain observable and retryable.</returns>
    public async ValueTask DisposeAsync()
    {
        _stopping = true;
        await _capture.DisposeAsync().ConfigureAwait(false);
        if (_failedPreparation is { } owner)
        {
            await owner.DisposeAsync().ConfigureAwait(false);
            _failedPreparation = null;
        }
    }
}
