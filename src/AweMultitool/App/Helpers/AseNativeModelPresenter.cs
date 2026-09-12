using System.Numerics;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Diagnostics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Connects AWT's ASE adapter to the shared native view, mouse controller, and exact scene inspection.</summary>
/// <remarks>This opt-in pilot supplies application policy only. Rendering, camera gestures, picking,
/// source retirement, and stale click rejection remain shared implementations.</remarks>
internal sealed class AseNativeModelPresenter : IAsyncDisposable
{
    private readonly NativeSceneView _view;
    private readonly NativeSceneCameraInput _input;
    private readonly TextBlock _details;
    private readonly ViewerParityTrace _trace;
    private SceneDocument? _expectedDocument;
    private bool _disposed;
    private long _operation;
    private TaskCompletionSource<float>? _layoutCompletion;

    /// <summary>Binds window-owned graphics to a persistent Models viewport without opening a device yet.</summary>
    internal AseNativeModelPresenter(NativeSceneView view, TextBlock details,
        Direct3D12Graphics graphics, ViewerParityTrace trace)
    {
        _view = view;
        _details = details;
        _trace = trace;
        _view.Configure(graphics);
        _view.ConfigureInspection(new SceneTriangleInspectionLimits(16_384, 65_536, 2_000_000, 16_384), 64);
        _input = new NativeSceneCameraInput(view, new NativeSceneCameraInputOptions(Vector3.UnitY,
            Math.PI / 12, 11 * Math.PI / 12, 2 * Math.PI, 0.8, 4, true));
        _input.StateChanged += OnCameraChanged;
        _input.ClickRequested += OnClick;
        _view.StateChanged += OnStateChanged;
        UiText.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionPrompt");
    }

    /// <summary>Admits and prepares the exact shared document, retaining the existing Explore generation inside its factory.</summary>
    /// <param name="document">The existing ASE conversion output; GLB bytes are never an input to this presenter.</param>
    /// <param name="snapshot">The exact Explore source retained during conversion.</param>
    /// <param name="cancellationToken">Linked selection and source-generation cancellation.</param>
    /// <returns>True after native adoption and mouse binding; presentation acknowledgement is recorded separately.</returns>
    internal async Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = ++_operation;
        _layoutCompletion?.TrySetCanceled();
        var admitted = await Task.Run(() =>
        {
            var accepted = AseNativePreviewAdmission.TryAdapt(document, out var scene, out var reason, cancellationToken);
            var bounds = accepted ? AseNativePreviewAdmission.Measure(scene!, cancellationToken) : null;
            return (Accepted: accepted, Scene: scene, Reason: reason, Bounds: bounds);
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireCurrent(operation, cancellationToken);
        _trace.Record("admission", new
        {
            profile = AseNativePreviewAdmission.Profile, admitted.Accepted, admitted.Reason,
            document.SourceIdentity, sourceGeneration = snapshot.Generation,
            documentFlow = "AseSceneBuilder -> AseNeutralSceneAdapter -> NativeSceneInput",
            visualParity = "not-assessed"
        });
        if (!admitted.Accepted) return false;

        _expectedDocument = admitted.Scene!;
        _view.Visibility = Visibility.Visible;
        // The mounted Models grid supplies its actual layout aspect. Resize thereafter is handled
        // by the shared view; it does not regenerate the camera or discard the orbit pivot.
        var aspect = await WaitForAspectAsync(operation, cancellationToken);
        var camera = AseNativePreviewAdmission.Frame(admitted.Bounds!, aspect);
        var appearance = new NativeSceneAppearance(camera.Pose, camera.Lens, new Vector3(0.04f),
            Vector3.UnitY, 1, Vector3.One);
        var sceneDocument = admitted.Scene!;
        var adopted = await _view.ReplaceAsync(token => AcquireAsync(sceneDocument, snapshot, token),
            new NativeScenePreparationOptions(256L * 1024 * 1024, 16 * 1024 * 1024, 256L * 1024 * 1024),
            appearance, new NativeSceneLimits(256UL * 1024 * 1024, 512UL * 1024 * 1024, 128UL * 1024 * 1024),
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireCurrent(operation, cancellationToken);
        if (!adopted)
        {
            _trace.Record("native-preparation-rejected", new { failure = _view.Snapshot.Failure?.ToString() });
            await ClearAsync();
            return false;
        }
        _input.Bind(camera, cancellationToken);
        RecordState("native-adopted");
        return true;
    }

    /// <summary>Acquires source retention only after shared preparation actually invokes this factory.</summary>
    private async Task<NativeSceneInput> AcquireAsync(SceneDocument document, BrowserSnapshot snapshot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var lease = snapshot.AcquireLease();
        ObservedNativeSourceLease? observed = null;
        try
        {
            observed = new ObservedNativeSourceLease(lease, _trace);
            return new NativeSceneInput(document, 0, observed);
        }
        catch
        {
            // Even trace construction or input validation failure must release the newly acquired source.
            if (observed is null) await lease.DisposeAsync();
            else await observed.DisposeAsync();
            throw;
        }
    }

    /// <summary>Awaits normal WinUI measurement without forcing native layout during renderer transitions.</summary>
    /// <param name="token">Current selection/source cancellation; cancellation also removes pending layout handlers.</param>
    /// <returns>The measured positive aspect of this still-current mounted viewport.</returns>
    private async Task<float> WaitForAspectAsync(long operation, CancellationToken token)
    {
        var completion = new TaskCompletionSource<float>(TaskCreationOptions.RunContinuationsAsynchronously);
        _layoutCompletion = completion;
        RoutedEventHandler loaded = (_, _) => ObserveAspect(completion, operation, token);
        SizeChangedEventHandler resized = (_, _) => ObserveAspect(completion, operation, token);
        _view.Loaded += loaded;
        _view.SizeChanged += resized;
        using var registration = token.Register(() => completion.TrySetCanceled(token));
        try
        {
            ObserveAspect(completion, operation, token);
            var aspect = await completion.Task;
            token.ThrowIfCancellationRequested();
            RequireCurrent(operation, token);
            return aspect;
        }
        finally
        {
            _view.Loaded -= loaded;
            _view.SizeChanged -= resized;
            if (ReferenceEquals(_layoutCompletion, completion)) _layoutCompletion = null;
        }
    }

    /// <summary>Observes only a current normal layout result; no renderer or layout operation is invoked.</summary>
    private void ObserveAspect(TaskCompletionSource<float> completion, long operation, CancellationToken token)
    {
        if (_disposed || operation != _operation || token.IsCancellationRequested) { completion.TrySetCanceled(token); return; }
        if (_view.IsLoaded && _view.ActualWidth > 0 && _view.ActualHeight > 0)
            completion.TrySetResult((float)(_view.ActualWidth / _view.ActualHeight));
    }

    /// <summary>Rejects a stale continuation before it can publish a camera, document, or native adoption.</summary>
    private void RequireCurrent(long operation, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_disposed || operation != _operation)
            throw new OperationCanceledException("The native Models presentation was replaced.", token);
    }

    /// <summary>Stops playback on navigation while retaining the native camera and prepared source.</summary>
    internal void SetPresentationActive(bool active)
    {
        if (_disposed) return;
        _view.SetPresentationActive(active);
        _trace.Record("presentation-active", new { active, cameraBound = _input.IsBound, _view.Snapshot.IsPlaying });
    }

    /// <summary>Invalidates camera/click authority before draining the old prepared source.</summary>
    internal async Task ClearAsync()
    {
        if (_disposed) return;
        var operation = ++_operation;
        _layoutCompletion?.TrySetCanceled();
        _input.ClearBinding();
        _expectedDocument = null;
        _view.Visibility = Visibility.Collapsed;
        UiText.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionPrompt");
        await _view.ClearAsync();
        if (_disposed || operation != _operation) return;
        RecordState("native-cleared");
    }

    /// <summary>Records the shared controller's actual camera state without issuing an application camera command.</summary>
    private void OnCameraChanged(object? sender, EventArgs args)
    {
        _trace.Record("camera-input", new
        {
            bound = _input.IsBound, camera = _input.State,
            failure = _input.Failure?.ToString(), _view.Snapshot.SampleRevision,
            _view.Snapshot.RequestIdentity
        });
    }

    /// <summary>Uses only shared stationary-click authority; every result is explicitly geometric, not pixel visibility evidence.</summary>
    private void OnClick(object? sender, NativeSceneCameraClickEventArgs click)
    {
        try
        {
            var accepted = _view.TryInspect(click, InspectionTriangleFaces.Both, InspectionMissBehavior.ClearSelection);
            var result = _view.Inspection;
            _trace.Record("inspection", new
            {
                accepted, click.Position, click.Snapshot.RequestIdentity,
                click.Snapshot.SampleRevision, click.Snapshot.PresentedRevision,
                camera = click.Snapshot.PresentedCamera,
                sourceGeneration = result.Domain?.SourceGeneration,
                occurrence = result.SelectedTarget?.OccurrenceIndex, result.SelectedNodeIndex,
                kind = result.CurrentResult?.Kind.ToString(), result.CurrentResult?.Distance,
                hitPosition = result.CurrentResult?.Position, result.CurrentResult?.PrimitiveIndex,
                result.CurrentResult?.TriangleIndex, result.HistoryCount,
                visibilityPolicy = "geometric-both-faces; no material-visibility or pixel-parity assertion"
            });
            if (result.SelectedNodeIndex is { } node && _view.Snapshot.Document is { } document)
                UiText.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionResult",
                    document.Nodes[node].Name, node, result.CurrentResult?.PrimitiveIndex, result.CurrentResult?.TriangleIndex);
            else UiText.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionPrompt");
        }
        catch (Exception exception)
        {
            _trace.Record("inspection-failure", new { failure = exception.ToString() });
            TabChrome.Report(nameof(AseNativeModelPresenter), exception);
        }
    }

    /// <summary>Records the current acknowledgement, independently of preparation returning success.</summary>
    private void OnStateChanged(object? sender, EventArgs args) => RecordState("native-state");

    /// <summary>Copies scalar state and exact document-reference equality without serializing geometry or pretending it was validated visually.</summary>
    private void RecordState(string kind)
    {
        var state = _view.Snapshot;
        _trace.Record(kind, new
        {
            state = state.State.ToString(), state.RequestIdentity, state.SceneIndex, state.SampleRevision,
            state.PresentedRevision, state.PresentationGeneration, state.PresentedCamera,
            state.IsSourceCurrent, state.IsPlaying, state.RetainedCleanupFailures,
            exactNormalizedDocument = _expectedDocument is not null && ReferenceEquals(state.Document, _expectedDocument),
            failure = state.Failure?.ToString()
        });
    }

    /// <summary>Drains the shared view while the window and its window-owned graphics are still alive.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        ++_operation;
        _layoutCompletion?.TrySetCanceled();
        _input.ClickRequested -= OnClick;
        _input.StateChanged -= OnCameraChanged;
        _view.StateChanged -= OnStateChanged;
        List<Exception> failures = [];
        try { _input.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        try { await _view.DisposeAsync(); RecordState("native-disposed"); }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count != 0) throw new AggregateException("Native Models retirement failed.", failures);
    }
}
