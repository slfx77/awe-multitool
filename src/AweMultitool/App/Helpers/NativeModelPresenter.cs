using AweMultitool.Core.Diagnostics;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models.Composition;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Supplies AWE model admission and identity to the shared native scene presenter.</summary>
/// <remarks>Layout, input, playback, inspection, source leases and retirement are shared implementations.</remarks>
internal sealed class NativeModelPresenter : IAsyncDisposable
{
    private readonly NativeScenePresenter _presenter;
    private readonly ViewerParityTrace? _trace;
    private readonly NativeScenePreview _preview;
    private readonly Action<StructuredDocument, CancellationToken>? _openSourceRecord;
    private ModelCompositionResult? _inspectionComposition;
    private CancellationToken _inspectionLifetime;

    /// <summary>Reports the exact adopted application model, browser snapshot and native request that failed.</summary>
    /// <remarks>Observers track their fallback work; no source lease transfers through this notification.</remarks>
    internal event Action<LegacyModelDocument, BrowserSnapshot?, long, Exception>? PresentationFailed;
    /// <summary>Reports a failed prepared or imported shared scene with its exact retained identity.</summary>
    internal event Action<ModelDocument, BrowserSnapshot?, long, Exception>? SharedPresentationFailed;
    /// <summary>Gets the explicit capability reason when the most recent prepared or imported scene was not admitted.</summary>
    internal string? ImportedUnsupportedReason { get; private set; }

    /// <summary>Creates the shared presenter around the pane's retained native controls and borrowed window services.</summary>
    /// <param name="preview">The retained shared viewport, camera, animation and inspection composition.</param>
    /// <param name="graphics">The window graphics owner retained through native retirement.</param>
    /// <param name="window">Borrowed localization and failure services.</param>
    /// <param name="trace">Optional existing application diagnostic writer.</param>
    /// <param name="openSourceRecord">Opens the original picked node in the pane's retained native inspector.</param>
    internal NativeModelPresenter(NativeScenePreview preview, Direct3D12Graphics graphics,
        IWindowWorkflowServices window, ViewerParityTrace? trace = null,
        Action<StructuredDocument, CancellationToken>? openSourceRecord = null)
    {
        _trace = trace;
        _preview = preview;
        _openSourceRecord = openSourceRecord;
        _presenter = new NativeScenePresenter(preview, graphics, window,
            trace is null ? null : trace.Record, openSourceRecord is null ? null : OpenSourceRecord);
        _presenter.PresentationFailed += OnPresentationFailed;
    }

    /// <summary>Preserves the existing model-preview call with its radius-scaled camera and walk defaults.</summary>
    /// <param name="document">The game builder's exact prepared model.</param>
    /// <param name="snapshot">The existing browser source, or null for an independent file.</param>
    /// <param name="cancellationToken">The caller's source and selection lifetime.</param>
    /// <returns>The shared admission and binding task.</returns>
    internal Task<bool> TryShowAsync(LegacyModelDocument document, BrowserSnapshot? snapshot, CancellationToken cancellationToken) =>
        TryShowAsync(document, snapshot, false, null, cancellationToken);

    /// <summary>Retains this preparation's source recipe through native adoption and command copying.</summary>
    /// <param name="document">The exact application-prepared scene.</param><param name="snapshot">Its source snapshot.</param>
    /// <param name="captureCommand">The immutable source options matching this preparation.</param>
    /// <param name="cancellationToken">The source and selection lifetime.</param>
    /// <returns>The shared adoption task.</returns>
    internal Task<bool> TryShowAsync(LegacyModelDocument document, BrowserSnapshot? snapshot,
        NativeCaptureCommand captureCommand, CancellationToken cancellationToken) =>
        TryShowAsync(document, snapshot, false, null, null, captureCommand, cancellationToken);

    /// <summary>Feeds a retained shared scene into native presentation with model camera defaults.</summary>
    /// <param name="scene">The complete directly prepared or imported shared scene.</param>
    /// <param name="snapshot">The existing browser source, or null for an independent file.</param>
    /// <param name="captureCommand">The exact source recipe, or null when native state has no replayable source command.</param>
    /// <param name="cancellationToken">Source and selected-row lifetime.</param>
    /// <returns>Whether native binding succeeded; ImportedUnsupportedReason distinguishes capability rejection from resource failure.</returns>
    internal Task<bool> TryShowAsync(ModelDocument scene, BrowserSnapshot? snapshot,
        NativeCaptureCommand? captureCommand, CancellationToken cancellationToken)
        => TryShowAsync(scene, snapshot, false, null, null, captureCommand, null, cancellationToken);

    /// <summary>Admits a shared scene with the same camera, map and source lifetime used by assembled levels.</summary>
    /// <param name="scene">The retained shared scene, independent of its original readers.</param>
    /// <param name="snapshot">The borrowed source snapshot retained by the shared native owner.</param>
    /// <param name="preserveCamera">Whether this same source's recomposition retains its camera.</param>
    /// <param name="eyeHeight">Optional world-space walk height; null retains model defaults.</param>
    /// <param name="retainedCamera">The camera captured before canceling the previous preparation.</param>
    /// <param name="captureCommand">The exact source and occurrence recipe, or null to omit capture replay.</param>
    /// <param name="mapCoordinates">Optional world coordinates used by the overview and scene variants.</param>
    /// <param name="cancellationToken">The selection and source lifetime.</param>
    /// <returns>Whether binding succeeded; capability rejection remains distinct from a resource failure.</returns>
    internal Task<bool> TryShowAsync(ModelDocument scene, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera,
        NativeCaptureCommand? captureCommand, MapCoordinateSpace? mapCoordinates, CancellationToken cancellationToken)
        => TryShowAsync(scene, snapshot, preserveCamera, eyeHeight, retainedCamera, captureCommand,
            mapCoordinates, null, cancellationToken);

    /// <summary>Admits a complete level scene with its independently timed animations under Shared's playback owner.</summary>
    /// <param name="scene">The complete directly prepared document retained through native retirement.</param>
    /// <param name="snapshot">The borrowed source snapshot retained by the shared native owner.</param>
    /// <param name="preserveCamera">Whether recomposition of the same source retains its camera.</param>
    /// <param name="eyeHeight">Optional world-space walk height; null retains model defaults.</param>
    /// <param name="retainedCamera">The camera captured before canceling the previous preparation.</param>
    /// <param name="captureCommand">The exact source and occurrence recipe, or null to omit capture replay.</param>
    /// <param name="mapCoordinates">Optional world coordinates retained across scene selection.</param>
    /// <param name="animationTimeline">The immutable policy for this exact document, or null for existing single-clip controls.</param>
    /// <param name="cancellationToken">The selection and source lifetime.</param>
    /// <returns>Whether binding succeeded; capability rejection remains distinct from a resource failure.</returns>
    /// <exception cref="ArgumentException">The timeline belongs to another document.</exception>
    internal Task<bool> TryShowAsync(ModelDocument scene, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera,
        NativeCaptureCommand? captureCommand, MapCoordinateSpace? mapCoordinates,
        SceneAnimationTimeline? animationTimeline, CancellationToken cancellationToken) =>
        TryShowAsync(scene, snapshot, preserveCamera, eyeHeight, retainedCamera, captureCommand,
            mapCoordinates, animationTimeline, null, cancellationToken);

    /// <summary>Retains exact composed placement mappings for navigation to original source node records.</summary>
    /// <param name="scene">The prepared immutable document.</param><param name="snapshot">Its retained browser source.</param>
    /// <param name="preserveCamera">Whether recomposition retains the camera.</param><param name="eyeHeight">Optional walk height.</param>
    /// <param name="retainedCamera">Previously captured camera.</param><param name="captureCommand">Exact capture recipe, or null when unavailable.</param>
    /// <param name="mapCoordinates">Optional world coordinates.</param><param name="animationTimeline">This document's clock policy.</param>
    /// <param name="composition">Original placement mappings for this exact document, or null for an uncomposed source.</param>
    /// <param name="cancellationToken">The source and selection lifetime retained by inspection.</param>
    /// <returns>Whether Shared adopted the prepared scene.</returns>
    /// <exception cref="ArgumentException">A timeline or composition belongs to another document.</exception>
    internal async Task<bool> TryShowAsync(ModelDocument scene, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera,
        NativeCaptureCommand? captureCommand, MapCoordinateSpace? mapCoordinates,
        SceneAnimationTimeline? animationTimeline, ModelCompositionResult? composition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (composition is not null && !ReferenceEquals(composition.Document, scene))
            throw new ArgumentException("The composition belongs to another scene document.", nameof(composition));
        if (animationTimeline is not null && !ReferenceEquals(animationTimeline.Document, scene))
            throw new ArgumentException("The animation timeline belongs to another scene document.", nameof(animationTimeline));
        cancellationToken.ThrowIfCancellationRequested();
        _inspectionComposition = composition;
        _inspectionLifetime = cancellationToken;
        ImportedUnsupportedReason = null;
        bool shown;
        try
        {
            shown = await _presenter.TryShowAsync(async token =>
                await PrepareSharedSceneAsync(scene, scene.DefaultSceneIndex, captureCommand,
                    mapCoordinates, animationTimeline, token),
                snapshot, preserveCamera, eyeHeight, retainedCamera, cancellationToken);
        }
        catch (NativeSceneCapabilityException failure)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ImportedUnsupportedReason = failure.Message;
            shown = false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        _trace?.Record("admission", new
        {
            profile = SharedProfile(scene),
            Accepted = shown,
            Reason = ImportedUnsupportedReason,
            scene.SourceIdentity,
            sourceGeneration = snapshot?.Generation,
            documentFlow = "Retained ModelDocument -> NativeSceneInput",
            producer = scene.SourceFormat,
            scene.DefaultSceneIndex,
            sceneIndex = scene.DefaultSceneIndex,
            clips = scene.Animations.Count,
            visualParity = "not-assessed"
        });
        return shown;
    }

    /// <summary>Adapts the application document inside the shared current-request boundary, then presents its owned scene.</summary>
    /// <param name="document">The existing game builder's model and resolved images.</param>
    /// <param name="snapshot">The exact source snapshot, or null for an independent prepared file.</param>
    /// <param name="cancellationToken">The caller's source and selection cancellation.</param>
    /// <param name="preserveCamera">Retains the current camera when recomposing the same world.</param>
    /// <param name="eyeHeight">Optional explicit world-space walk eye height; null retains model defaults.</param>
    /// <returns>Whether native admission and binding succeeded; real frame acknowledgement remains separate.</returns>
    internal Task<bool> TryShowAsync(LegacyModelDocument document, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, CancellationToken cancellationToken) =>
        TryShowAsync(document, snapshot, preserveCamera, eyeHeight, null, cancellationToken);

    /// <summary>Adapts a recomposed scene while optionally restoring a camera captured before old selection cancellation.</summary>
    /// <param name="document">The same-world recomposition's prepared game model.</param>
    /// <param name="snapshot">The exact borrowed source snapshot, or null for an independent prepared file.</param>
    /// <param name="preserveCamera">Whether to restore the captured or still-current native camera.</param>
    /// <param name="eyeHeight">Optional explicit world-space walk eye height.</param>
    /// <param name="retainedCamera">The immutable camera captured before cancellation; ignored when preservation is false.</param>
    /// <param name="cancellationToken">The replacement selection and source lifetime.</param>
    /// <returns>The existing shared admission, binding and source-retention operation.</returns>
    internal Task<bool> TryShowAsync(LegacyModelDocument document, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera, CancellationToken cancellationToken)
        => TryShowAsync(document, snapshot, preserveCamera, eyeHeight, retainedCamera, null, cancellationToken);

    /// <summary>Adopts a model or level with captured source switches and optional same-world camera retention.</summary>
    /// <param name="document">The prepared application document.</param><param name="snapshot">The exact source snapshot.</param>
    /// <param name="preserveCamera">Whether the same world's camera is retained.</param><param name="eyeHeight">Optional walk height.</param>
    /// <param name="retainedCamera">A camera captured before old-source cancellation.</param>
    /// <param name="captureCommand">Immutable source options, or null when command replay is unavailable.</param>
    /// <param name="cancellationToken">The replacement selection and source lifetime.</param>
    /// <returns>The existing shared adoption operation.</returns>
    internal Task<bool> TryShowAsync(LegacyModelDocument document, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera,
        NativeCaptureCommand? captureCommand, CancellationToken cancellationToken)
        => TryShowAsync(document, snapshot, preserveCamera, eyeHeight, retainedCamera, captureCommand, null, cancellationToken);

    /// <summary>Admits an optional level overview into the same shared scene, inspection and source lifetime.</summary>
    /// <param name="document">The prepared application document.</param><param name="snapshot">The exact source snapshot.</param>
    /// <param name="preserveCamera">Whether the same world's camera is retained.</param><param name="eyeHeight">Optional walk height.</param>
    /// <param name="retainedCamera">A camera captured before old-source cancellation.</param>
    /// <param name="captureCommand">Immutable source options, or null when command replay is unavailable.</param>
    /// <param name="mapCoordinates">The selected level scenario's normalized coordinates, or null to omit the overview.</param>
    /// <param name="cancellationToken">The replacement selection and source lifetime.</param>
    /// <returns>The existing shared adoption operation, including the optional shared map presentation.</returns>
    internal async Task<bool> TryShowAsync(LegacyModelDocument document, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera,
        NativeCaptureCommand? captureCommand, MapCoordinateSpace? mapCoordinates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        _inspectionComposition = null;
        _inspectionLifetime = cancellationToken;
        ImportedUnsupportedReason = null;
        ModelDocument? adaptedScene = null;
        bool shown;
        try
        {
            shown = await _presenter.TryShowAsync(async token =>
            {
                var admitted = await Task.Run(() =>
                {
                    var accepted = NativeModelPreviewAdmission.TryAdapt(document, 0, out var scene, out var reason, token);
                    return (Accepted: accepted, Scene: scene, Reason: reason);
                }, token);
                token.ThrowIfCancellationRequested();
                if (!admitted.Accepted)
                {
                    ImportedUnsupportedReason = admitted.Reason;
                    return null;
                }
                adaptedScene = admitted.Scene;
                return CreateModelPresentation(document, admitted.Scene!, 0, snapshot, captureCommand, mapCoordinates);
            }, snapshot, preserveCamera, eyeHeight, retainedCamera, cancellationToken);
        }
        catch (NativeSceneCapabilityException failure)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ImportedUnsupportedReason = failure.Message;
            shown = false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        _trace?.Record("admission", new
        {
            profile = NativeModelPreviewAdmission.Profile,
            Accepted = shown,
            Reason = ImportedUnsupportedReason,
            document.SourceIdentity,
            sourceGeneration = snapshot?.Generation,
            additiveMaterials = document.Materials.Count(static material => material.AlphaMode == ModelAlphaMode.Add),
            nativeAdditiveMaterials = adaptedScene?.Materials.Count(static material =>
                material.AlphaMode == Slfx77.Multitool.Core.Models.SceneAlphaMode.Additive),
            documentFlow = "LegacyModelDocument -> ModelNeutralSceneAdapter -> NativeSceneInput",
            producer = document.SourceKind.ToString(),
            visualParity = "not-assessed"
        });
        return shown;
    }

    /// <summary>Retains one normalized game document while Shared changes its selected roots and native input.</summary>
    /// <param name="document">The original application identity used by fallback and source navigation.</param>
    /// <param name="scene">The complete owned scene, converted once for this source preparation.</param>
    /// <param name="sceneIndex">The exact authored scene ordinal.</param>
    /// <param name="snapshot">The borrowed source snapshot retained by Shared's native input.</param>
    /// <param name="captureCommand">The unchanged source recipe used with the selected native capture state.</param>
    /// <param name="mapCoordinates">Optional world coordinates shared by the source's scene variants.</param>
    /// <returns>A presentation whose selection callback borrows the same normalized arrays and source identity.</returns>
    private NativeScenePresentation CreateModelPresentation(LegacyModelDocument document, ModelDocument scene,
        int sceneIndex, BrowserSnapshot? snapshot, NativeCaptureCommand? captureCommand, MapCoordinateSpace? mapCoordinates) =>
        new(scene, document, (bounds, aspect) => NativeModelPreviewAdmission.Frame(scene, bounds, aspect), sceneIndex)
        {
            ResolveVisualWalls = true,
            InitialLightDirection = ModelSourceFacing.ResolvePreviewLightDirection(scene),
            AnimationLabels = CreateAnimationLabels(scene),
            CreateCaptureCommand = captureCommand is null ? null : captureCommand.Format,
            MapCoordinates = mapCoordinates,
            PrepareSceneAsync = (index, token) =>
            {
                token.ThrowIfCancellationRequested();
                _trace?.Record("scene-admission", new
                {
                    phase = "descriptor-created",
                    admissionPending = true,
                    profile = NativeModelPreviewAdmission.Profile,
                    sceneIndex = index,
                    document.SourceIdentity,
                    sourceGeneration = snapshot?.Generation,
                    documentFlow = "Retained ModelDocument -> NativeSceneInput",
                    visualParity = "not-assessed"
                });
                return Task.FromResult(CreateModelPresentation(document, scene, index, snapshot, captureCommand, mapCoordinates));
            }
        };

    /// <summary>Describes retained shared roots for Shared's owned native preparation without resampling the document.</summary>
    /// <param name="scene">The complete directly prepared or imported document.</param>
    /// <param name="sceneIndex">The requested scene ordinal; duplicate labels do not affect selection.</param>
    /// <param name="captureCommand">The immutable source recipe, or null when command replay is unavailable.</param>
    /// <param name="mapCoordinates">Optional world coordinates retained across authored scene selection.</param>
    /// <param name="animationTimeline">The exact document's independent timing policy, or null for existing single-clip presentation.</param>
    /// <param name="cancellationToken">Shared preparation and source lifetime.</param>
    /// <returns>The source identity, capture recipe and repeatable selection callback; Shared measures its own prepared sample.</returns>
    /// <exception cref="OperationCanceledException">The source or selection is canceled.</exception>
    private static Task<NativeScenePresentation> PrepareSharedSceneAsync(ModelDocument scene, int sceneIndex,
        NativeCaptureCommand? captureCommand, MapCoordinateSpace? mapCoordinates,
        SceneAnimationTimeline? animationTimeline, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new NativeScenePresentation(scene, scene, (bounds, aspect) => NativeModelPreviewAdmission.Frame(scene, bounds, aspect), sceneIndex)
        {
            ResolveVisualWalls = true,
            InitialLightDirection = ModelSourceFacing.ResolvePreviewLightDirection(scene),
            AnimationLabels = CreateAnimationLabels(scene),
            CreateCaptureCommand = captureCommand is null ? null : captureCommand.Format,
            MapCoordinates = mapCoordinates,
            AnimationTimeline = animationTimeline,
            PrepareSceneAsync = (index, token) => PrepareSharedSceneAsync(scene, index, captureCommand,
                mapCoordinates, animationTimeline, token)
        });
    }

    /// <summary>Supplies concise source filenames only for AWE's Granny animation producers.</summary>
    /// <param name="scene">The unchanged prepared document, including original clip indices and source metadata.</param>
    /// <returns>Copied presentation labels, or null to preserve all other producers' authored captions.</returns>
    private static NativeSceneAnimationLabels? CreateAnimationLabels(ModelDocument scene)
    {
        if (scene.Animations.Count == 0 ||
            scene.SourceFormat is not ("Granny1" or "Granny2" or "awt.grn" or "awt.gr2" or "awt.bfbb.appearance"))
        {
            return null;
        }
        return new NativeSceneAnimationLabels(Enumerable.Range(0, scene.Animations.Count)
            .Select(index => ModelDetailsPresentation.AnimationLabel(scene, index)));
    }

    /// <summary>Preserves the GLB diagnostic identifier while distinguishing scenes prepared directly by game adapters.</summary>
    /// <param name="scene">The retained scene whose declared producer identifies its preparation.</param>
    /// <returns>The invariant native admission profile; filenames do not determine the producer.</returns>
    private static string SharedProfile(ModelDocument scene) =>
        scene.SourceFormat == "glTF2" ? "awt-imported-glb" : "awt-prepared-scene";

    /// <summary>Captures the current shared camera before the caller cancels a same-world recomposition request.</summary>
    /// <returns>The exact immutable camera and mode, or null when no live binding remains.</returns>
    internal NativeSceneCameraState? CaptureCameraState() => _presenter.CaptureCameraState();

    /// <summary>Transfers a ready camera through the scene's retained motion and collision owner.</summary>
    internal bool TryApplyCamera(CameraNavigationState camera) => _presenter.TryApplyCamera(camera);

    /// <summary>Frames the exact selected occurrence in the current animated scene.</summary>
    internal bool TryFrameSelection() => _presenter.TryFrameSelection();

    /// <summary>Delegates exact model, snapshot and request authority to the sole shared presenter.</summary>
    /// <param name="document">The original model identity from the failure event.</param>
    /// <param name="snapshot">The original borrowed browser snapshot.</param>
    /// <param name="requestIdentity">The captured native request identity.</param>
    /// <returns>Whether this uncanceled model still owns the shared presentation.</returns>
    internal bool IsCurrent(LegacyModelDocument document, BrowserSnapshot? snapshot, long requestIdentity) =>
        _presenter.IsCurrent(document, snapshot, requestIdentity);

    /// <summary>Checks exact imported-document identity against the existing shared request and source owner.</summary>
    /// <param name="scene">The imported document supplied to the presentation.</param>
    /// <param name="snapshot">Its original source snapshot.</param>
    /// <param name="requestIdentity">The failed native request identity.</param>
    /// <returns>Whether this imported scene still owns the live presentation.</returns>
    internal bool IsCurrent(ModelDocument scene, BrowserSnapshot? snapshot, long requestIdentity) =>
        _presenter.IsCurrent(scene, snapshot, requestIdentity);

    /// <summary>Stops playback on departure while retaining the prepared scene and camera.</summary>
    /// <param name="active">Whether the existing pane is being presented.</param>
    internal void SetPresentationActive(bool active) => _presenter.SetPresentationActive(active);

    /// <summary>Delegates cancellation, control clearing and native-source retirement to Shared.</summary>
    /// <returns>The observed shared clear operation.</returns>
    internal Task ClearAsync()
    {
        ImportedUnsupportedReason = null;
        _inspectionComposition = null;
        _inspectionLifetime = new CancellationToken(canceled: true);
        return _presenter.ClearAsync();
    }

    /// <summary>Resolves a freshly selected placement to its original node record without opening inferred file paths.</summary>
    /// <param name="inspection">The current selection supplied by Shared's guarded source command.</param>
    /// <remarks>Inspection generation is the native request identity, not the browser generation. The
    /// browser source is independently retained and canceled by the existing presenter.</remarks>
    private void OpenSourceRecord(NativeSceneInspectionSnapshot inspection)
    {
        if (_openSourceRecord is null || _inspectionLifetime.IsCancellationRequested) return;
        if (TryReadSourceRecord(inspection, out var details, out var token, requireSource: true))
        {
            _openSourceRecord(details!, token);
        }
    }

    internal bool TryReadSourceRecord(NativeSceneInspectionSnapshot inspection, out StructuredDocument? details,
        out CancellationToken token, bool requireSource = false)
    {
        details = null;
        token = _inspectionLifetime;
        if (token.IsCancellationRequested) return false;
        var state = _preview.View.Snapshot;
        var current = _preview.View.Inspection;
        if (!state.IsSourceCurrent || state.Document is not { } document || current.Domain is not { } domain ||
            !ReferenceEquals(inspection.Domain, domain) || inspection.SelectedTarget is null ||
            !inspection.SelectedTarget.Equals(current.SelectedTarget)) return false;
        if (!ModelInspectionSourceResolver.TryResolve(document, _inspectionComposition, domain,
                current.SelectedTarget, current.SelectedNodeIndex, domain.SourceIdentity, state.RequestIdentity, out var source))
        {
            if (requireSource) throw new InvalidOperationException("The selected node has no original source record in this composition.");
            return false;
        }
        details = ModelInspectionSourcePresentation.Create(source!, domain, current.SelectedTarget, token);
        token.ThrowIfCancellationRequested();
        return true;
    }

    /// <summary>Forwards only this adapter's model identity without changing failure or source ownership.</summary>
    /// <param name="identity">The exact model supplied by this adapter's preparation callback.</param>
    /// <param name="snapshot">The retained source identity from the failed request.</param>
    /// <param name="requestIdentity">The actual adopted native request.</param>
    /// <param name="failure">The original rendering failure.</param>
    private void OnPresentationFailed(object identity, BrowserSnapshot? snapshot, long requestIdentity, Exception failure)
    {
        if (identity is LegacyModelDocument model) PresentationFailed?.Invoke(model, snapshot, requestIdentity, failure);
        else if (identity is ModelDocument scene) SharedPresentationFailed?.Invoke(scene, snapshot, requestIdentity, failure);
    }

    /// <summary>Detaches the application event bridge and drains the existing shared native owner.</summary>
    /// <returns>The shared retirement task, including native or source-release failures.</returns>
    public ValueTask DisposeAsync()
    {
        _inspectionComposition = null;
        _inspectionLifetime = new CancellationToken(canceled: true);
        _presenter.PresentationFailed -= OnPresentationFailed;
        return _presenter.DisposeAsync();
    }
}
