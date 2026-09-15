using AweMultitool.Core.Diagnostics;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Browsing;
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

    /// <summary>Reports the exact adopted application model, browser snapshot and native request that failed.</summary>
    /// <remarks>Observers track their fallback work; no source lease transfers through this notification.</remarks>
    internal event Action<ModelDocument, BrowserSnapshot?, long, Exception>? PresentationFailed;

    /// <summary>Creates the shared presenter around the pane's retained native controls and borrowed window services.</summary>
    /// <param name="preview">The retained shared viewport, camera, animation and inspection composition.</param>
    /// <param name="graphics">The window graphics owner retained through native retirement.</param>
    /// <param name="window">Borrowed localization and failure services.</param>
    /// <param name="trace">Optional existing application diagnostic writer.</param>
    internal NativeModelPresenter(NativeScenePreview preview, Direct3D12Graphics graphics,
        IWindowWorkflowServices window, ViewerParityTrace? trace = null)
    {
        _trace = trace;
        _presenter = new NativeScenePresenter(preview, graphics, window,
            trace is null ? null : trace.Record);
        _presenter.PresentationFailed += OnPresentationFailed;
    }

    /// <summary>Preserves the existing model-preview call with its radius-scaled camera and walk defaults.</summary>
    /// <param name="document">The game builder's exact prepared model.</param>
    /// <param name="snapshot">The existing browser source, or null for an independent file.</param>
    /// <param name="cancellationToken">The caller's source and selection lifetime.</param>
    /// <returns>The shared admission and binding task.</returns>
    internal Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot? snapshot, CancellationToken cancellationToken) =>
        TryShowAsync(document, snapshot, false, null, cancellationToken);

    /// <summary>Retains this preparation's source recipe through native adoption and command copying.</summary>
    /// <param name="document">The exact application-prepared scene.</param><param name="snapshot">Its source snapshot.</param>
    /// <param name="captureCommand">The immutable source options matching this preparation.</param>
    /// <param name="cancellationToken">The source and selection lifetime.</param>
    /// <returns>The shared adoption task.</returns>
    internal Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot? snapshot,
        NativeCaptureCommand captureCommand, CancellationToken cancellationToken) =>
        TryShowAsync(document, snapshot, false, null, null, captureCommand, cancellationToken);

    /// <summary>Adapts the application document inside the shared current-request boundary, then presents its owned scene.</summary>
    /// <param name="document">The existing game builder's model and resolved images.</param>
    /// <param name="snapshot">The exact source snapshot, or null for an independent prepared file.</param>
    /// <param name="cancellationToken">The caller's source and selection cancellation.</param>
    /// <param name="preserveCamera">Retains the current camera when recomposing the same world.</param>
    /// <param name="eyeHeight">Optional explicit world-space walk eye height; null retains model defaults.</param>
    /// <returns>Whether native admission and binding succeeded; real frame acknowledgement remains separate.</returns>
    internal Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot? snapshot,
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
    internal Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera, CancellationToken cancellationToken)
        => TryShowAsync(document, snapshot, preserveCamera, eyeHeight, retainedCamera, null, cancellationToken);

    /// <summary>Adopts a model or level with captured source switches and optional same-world camera retention.</summary>
    /// <param name="document">The prepared application document.</param><param name="snapshot">The exact source snapshot.</param>
    /// <param name="preserveCamera">Whether the same world's camera is retained.</param><param name="eyeHeight">Optional walk height.</param>
    /// <param name="retainedCamera">A camera captured before old-source cancellation.</param>
    /// <param name="captureCommand">Immutable source options, or null when command replay is unavailable.</param>
    /// <param name="cancellationToken">The replacement selection and source lifetime.</param>
    /// <returns>The existing shared adoption operation.</returns>
    internal Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot? snapshot,
        bool preserveCamera, float? eyeHeight, NativeSceneCameraState? retainedCamera,
        NativeCaptureCommand? captureCommand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _presenter.TryShowAsync(async token =>
        {
            var admitted = await Task.Run(() =>
            {
                var accepted = NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, token);
                var bounds = accepted ? NativeModelPreviewAdmission.Measure(scene!, token) : null;
                return (Accepted: accepted, Scene: scene, Reason: reason, Bounds: bounds);
            }, token);
            token.ThrowIfCancellationRequested();
            _trace?.Record("admission", new
            {
                profile = NativeModelPreviewAdmission.Profile, admitted.Accepted, admitted.Reason,
                document.SourceIdentity, sourceGeneration = snapshot?.Generation,
                additiveMaterials = document.Materials.Count(static material => material.AlphaMode == ModelAlphaMode.Add),
                nativeAdditiveMaterials = admitted.Scene?.Materials.Count(static material =>
                    material.AlphaMode == Slfx77.Multitool.Core.Models.SceneAlphaMode.Additive),
                documentFlow = "ModelDocument -> ModelNeutralSceneAdapter -> NativeSceneInput",
                producer = document.SourceKind.ToString(), visualParity = "not-assessed"
            });
            return admitted.Accepted
                ? new NativeScenePresentation(admitted.Scene!, admitted.Bounds!, document, NativeModelPreviewAdmission.Frame)
                { CreateCaptureCommand = captureCommand is null ? null : captureCommand.Format }
                : null;
        }, snapshot, preserveCamera, eyeHeight, retainedCamera, cancellationToken);
    }

    /// <summary>Captures the current shared camera before the caller cancels a same-world recomposition request.</summary>
    /// <returns>The exact immutable camera and mode, or null when no live binding remains.</returns>
    internal NativeSceneCameraState? CaptureCameraState() => _presenter.CaptureCameraState();

    /// <summary>Delegates exact model, snapshot and request authority to the sole shared presenter.</summary>
    /// <param name="document">The original model identity from the failure event.</param>
    /// <param name="snapshot">The original borrowed browser snapshot.</param>
    /// <param name="requestIdentity">The captured native request identity.</param>
    /// <returns>Whether this uncanceled model still owns the shared presentation.</returns>
    internal bool IsCurrent(ModelDocument document, BrowserSnapshot? snapshot, long requestIdentity) =>
        _presenter.IsCurrent(document, snapshot, requestIdentity);

    /// <summary>Stops playback on departure while retaining the prepared scene and camera.</summary>
    /// <param name="active">Whether the existing pane is being presented.</param>
    internal void SetPresentationActive(bool active) => _presenter.SetPresentationActive(active);

    /// <summary>Delegates cancellation, control clearing and native-source retirement to Shared.</summary>
    /// <returns>The observed shared clear operation.</returns>
    internal Task ClearAsync() => _presenter.ClearAsync();

    /// <summary>Forwards only this adapter's model identity without changing failure or source ownership.</summary>
    /// <param name="identity">The exact model supplied by this adapter's preparation callback.</param>
    /// <param name="snapshot">The retained source identity from the failed request.</param>
    /// <param name="requestIdentity">The actual adopted native request.</param>
    /// <param name="failure">The original rendering failure.</param>
    private void OnPresentationFailed(object identity, BrowserSnapshot? snapshot, long requestIdentity, Exception failure)
    {
        if (identity is ModelDocument model) PresentationFailed?.Invoke(model, snapshot, requestIdentity, failure);
    }

    /// <summary>Detaches the application event bridge and drains the existing shared native owner.</summary>
    /// <returns>The shared retirement task, including native or source-release failures.</returns>
    public ValueTask DisposeAsync()
    {
        _presenter.PresentationFailed -= OnPresentationFailed;
        return _presenter.DisposeAsync();
    }
}
