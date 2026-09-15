using System.Numerics;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Diagnostics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Connects AWE's normalized model adapter to the shared native view, mouse controller, and exact scene inspection.</summary>
/// <remarks>This capability-admitted presenter supplies application policy only. Rendering, camera gestures, picking,
/// source retirement, and stale click rejection remain shared implementations.</remarks>
internal sealed class NativeModelPresenter : IAsyncDisposable
{
    private readonly NativeSceneView _view;
    private readonly NativeSceneCameraInput _input;
    private readonly TextBlock _details;
    private readonly NativeSceneAnimationControls _animationControls;
    private readonly NativeSceneCameraControls _cameraControls;
    private readonly ViewerParityTrace? _trace;
    private readonly IWindowWorkflowServices _window;
    private SceneDocument? _expectedDocument;
    private ModelDocument? _adoptedModel;
    private BrowserSnapshot? _adoptedSource;
    private long _adoptedRequest;
    private long _adoptedOperation;
    private CancellationToken _adoptedCancellation;
    private bool _failureReported;
    private bool _disposed;
    private long _operation;
    private TaskCompletionSource<float>? _layoutCompletion;

    /// <summary>Reports one current adopted request's rendering failure on the UI dispatcher.</summary>
    /// <remarks>The observer owns and tracks fallback work. The model, snapshot and request identify the failed attempt;
    /// no source lease transfers through this event, and cancellation or retirement does not raise it.</remarks>
    internal event Action<ModelDocument, BrowserSnapshot?, long, Exception>? PresentationFailed;

    /// <summary>Binds window-owned graphics to a persistent Models viewport without opening a device yet.</summary>
    /// <param name="view">The retained native Models view on its owning UI thread.</param>
    /// <param name="details">The shared-localized inspection text owned by the containing pane.</param>
    /// <param name="animationControls">Retained shared controls whose bindings are retired before the native view.</param>
    /// <param name="cameraControls">Retained shared camera commands bound to this presenter's existing input owner.</param>
    /// <param name="graphics">The borrowed graphics owner retained until this view retires.</param>
    /// <param name="window">The containing window's borrowed localization and diagnostic services.</param>
    /// <param name="trace">Optional borrowed developer trace; ordinary previews perform no trace serialization.</param>
    /// <exception cref="ArgumentNullException">Required controls or window services are null.</exception>
    internal NativeModelPresenter(NativeSceneView view, TextBlock details,
        NativeSceneAnimationControls animationControls, NativeSceneCameraControls cameraControls, Direct3D12Graphics graphics, IWindowWorkflowServices window, ViewerParityTrace? trace = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(animationControls);
        ArgumentNullException.ThrowIfNull(cameraControls);
        _window = window;
        _view = view;
        _details = details;
        _animationControls = animationControls;
        _cameraControls = cameraControls;
        _trace = trace;
        _view.Configure(graphics);
        _view.ConfigureInspection(new SceneTriangleInspectionLimits(16_384, 65_536, 2_000_000, 16_384), 64);
        // Complete fallible localization before registering an input owner that the containing pane has not received yet.
        _window.Localization.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionPrompt");
        _animationControls.SetLocalization(_window.Localization);
        _cameraControls.SetLocalization(_window.Localization);
        _input = new NativeSceneCameraInput(view, new NativeSceneCameraInputOptions(Vector3.UnitY,
            Math.PI / 12, 11 * Math.PI / 12, 2 * Math.PI, 0.8, 4, true, namedViewFront: -Vector3.UnitZ));
        _input.StateChanged += OnCameraChanged;
        _input.ClickRequested += OnClick;
        _view.StateChanged += OnStateChanged;
    }

    /// <summary>Admits and prepares the exact shared document, retaining the existing Explore generation inside its factory.</summary>
    /// <param name="document">The existing ASE or Granny conversion output; GLB bytes are never an input to this presenter.</param>
    /// <param name="snapshot">The exact Explore source retained during conversion, or null for a fully prepared independent file.</param>
    /// <param name="cancellationToken">Linked selection and source-generation cancellation.</param>
    /// <returns>True after native adoption and mouse binding; presentation acknowledgement is recorded separately.</returns>
    internal async Task<bool> TryShowAsync(ModelDocument document, BrowserSnapshot? snapshot,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = ++_operation;
        ResetFailureObservation();
        _cameraControls.ClearBinding();
        _animationControls.ClearBinding();
        _animationControls.Visibility = Visibility.Collapsed;
        _layoutCompletion?.TrySetCanceled();
        var admitted = await Task.Run(() =>
        {
            var accepted = NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, cancellationToken);
            var bounds = accepted ? NativeModelPreviewAdmission.Measure(scene!, cancellationToken) : null;
            return (Accepted: accepted, Scene: scene, Reason: reason, Bounds: bounds);
        }, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireCurrent(operation, cancellationToken);
        _trace?.Record("admission", new
        {
            profile = NativeModelPreviewAdmission.Profile, admitted.Accepted, admitted.Reason,
            document.SourceIdentity, sourceGeneration = snapshot?.Generation,
            documentFlow = "ModelDocument -> ModelNeutralSceneAdapter -> NativeSceneInput",
            producer = document.SourceKind.ToString(),
            visualParity = "not-assessed"
        });
        if (!admitted.Accepted) return false;

        _expectedDocument = admitted.Scene!;
        _view.Visibility = Visibility.Visible;
        // The mounted Models grid supplies its actual layout aspect. Resize thereafter is handled
        // by the shared view; it does not regenerate the camera or discard the orbit pivot.
        var aspect = await WaitForAspectAsync(operation, cancellationToken);
        var camera = NativeModelPreviewAdmission.Frame(admitted.Bounds!, aspect);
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
            _trace?.Record("native-preparation-rejected", new { failure = _view.Snapshot.Failure?.ToString() });
            await ClearAsync();
            return false;
        }
        var radius = (float)Math.Max(admitted.Bounds!.Radius, 0.01);
        var eyeHeight = radius * 0.034f; // Existing standalone model preview policy; levels supply game body units.
        var unitScale = eyeHeight / 112f;
        var motion = new CameraMotionOptions(Vector3.UnitY, unitScale,
            flySpeed: radius * 0.6f / unitScale, walkSpeed: eyeHeight * 3.5f / unitScale,
            minimumSpeed: radius * 0.002f / unitScale, maximumFlySpeed: radius * 10f / unitScale,
            maximumWalkSpeed: radius * 2f / unitScale);
        var collision = _view.CreateGeometryCollisionProvider(eyeHeight, eyeHeight * 0.35f,
            radius * 4f, 2_000_000, cancellationToken);
        _input.Bind(camera, motion, collision, cancellationToken);
        _cameraControls.Bind(_input);
        _adoptedModel = document;
        _adoptedSource = snapshot;
        _adoptedRequest = _view.Snapshot.RequestIdentity;
        _adoptedOperation = operation;
        _adoptedCancellation = cancellationToken;
        BindAnimations(sceneDocument, operation, cancellationToken);
        try { RecordState("native-adopted"); }
        finally { ObservePresentationFailure(); }
        return true;
    }

    /// <summary>Offers exact source clips through shared controls, selecting the first paused without starting playback.</summary>
    /// <param name="document">The immutable scene just adopted by the native view.</param>
    /// <param name="operation">The current presenter request, rechecked after native sample and binding callbacks.</param>
    /// <param name="cancellationToken">The admitted source and selection lifetime.</param>
    /// <exception cref="InvalidOperationException">The initial clip cannot produce a complete native sample.</exception>
    private void BindAnimations(SceneDocument document, long operation, CancellationToken cancellationToken)
    {
        if (document.Animations.Count == 0) return;
        var clips = document.Animations.Select((clip, index) =>
            new NativeSceneAnimationClip(index, clip.DurationSeconds)).ToArray();
        var first = clips[0];
        var sampled = first.IntervalEndSeconds is > 0
            ? _view.SeekPlayback(first.ClipIndex, 0, first.IntervalEndSeconds.Value, false, cancellationToken)
            : _view.Seek(first.ClipIndex, 0, cancellationToken);
        if (!sampled)
            throw _view.Snapshot.Failure ?? new InvalidOperationException("The initial animation sample is unavailable.");
        RequireCurrent(operation, cancellationToken);
        _animationControls.Bind(_view, clips, cancellationToken);
        RequireCurrent(operation, cancellationToken);
        _animationControls.Visibility = Visibility.Visible;
    }

    /// <summary>Acquires source retention only after shared preparation actually invokes this factory.</summary>
    private async Task<NativeSceneInput> AcquireAsync(SceneDocument document, BrowserSnapshot? snapshot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Direct files have already been decoded into owned scene/image arrays. Their selection
        // cancellation remains authoritative; no unrelated Explore source is acquired.
        if (snapshot is null) return new NativeSceneInput(document, 0);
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
        _trace?.Record("presentation-active", new { active, cameraBound = _input.IsBound, _view.Snapshot.IsPlaying });
    }

    /// <summary>Invalidates camera/click authority before draining the old prepared source.</summary>
    internal async Task ClearAsync()
    {
        if (_disposed) return;
        var operation = ++_operation;
        ResetFailureObservation();
        _layoutCompletion?.TrySetCanceled();
        _input.ClearBinding();
        _cameraControls.ClearBinding();
        _animationControls.ClearBinding();
        _animationControls.Visibility = Visibility.Collapsed;
        _expectedDocument = null;
        _view.Visibility = Visibility.Collapsed;
        _window.Localization.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionPrompt");
        await _view.ClearAsync();
        if (_disposed || operation != _operation) return;
        RecordState("native-cleared");
    }

    /// <summary>Records the shared controller's actual camera state without issuing an application camera command.</summary>
    private void OnCameraChanged(object? sender, EventArgs args)
    {
        _trace?.Record("camera-input", new
        {
            bound = _input.IsBound, mode = _input.Mode.ToString(), camera = _input.State,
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
            _trace?.Record("inspection", new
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
                _window.Localization.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionResult",
                    document.Nodes[node].Name, node, result.CurrentResult?.PrimitiveIndex, result.CurrentResult?.TriangleIndex);
            else _window.Localization.Bind(_details, TextBlock.TextProperty, "NativeModels.InspectionPrompt");
        }
        catch (Exception exception)
        {
            try { _trace?.Record("inspection-failure", new { failure = exception.ToString() }); }
            catch (Exception traceFailure)
            {
                _window.ReportFailure(nameof(NativeModelPresenter),
                    new AggregateException("Inspection failure reporting failed.", exception, traceFailure));
                return;
            }
            _window.ReportFailure(nameof(NativeModelPresenter), exception);
        }
    }

    /// <summary>Observes dispatcher-published presentation state and signals a current late failure even if tracing fails.</summary>
    private void OnStateChanged(object? sender, EventArgs args)
    {
        try { RecordState("native-state"); }
        finally { ObservePresentationFailure(); }
    }

    /// <summary>Checks exact adopted model, source, attempt and renderer authority before deferred fallback starts.</summary>
    /// <param name="document">The original normalized application model from the failure event.</param>
    /// <param name="snapshot">The exact Explore snapshot, or null for this independently prepared file selection.</param>
    /// <param name="requestIdentity">The shared renderer request captured after native adoption.</param>
    /// <returns>Whether this uncanceled attempt still owns the matching native document on the UI thread.</returns>
    internal bool IsCurrent(ModelDocument document, BrowserSnapshot? snapshot, long requestIdentity)
    {
        if (_disposed || _adoptedOperation != _operation || _adoptedCancellation.IsCancellationRequested ||
            snapshot?.CancellationToken.IsCancellationRequested == true || !ReferenceEquals(document, _adoptedModel) ||
            !ReferenceEquals(snapshot, _adoptedSource) || requestIdentity != _adoptedRequest)
        {
            return false;
        }

        var state = _view.Snapshot;
        return state.IsSourceCurrent && state.RequestIdentity == requestIdentity &&
               ReferenceEquals(state.Document, _expectedDocument);
    }

    /// <summary>Signals at most once for a failed adopted request; normal cancellation and retired scenes have no authority.</summary>
    private void ObservePresentationFailure()
    {
        if (_failureReported || _adoptedModel is not { } model ||
            !IsCurrent(model, _adoptedSource, _adoptedRequest))
        {
            return;
        }

        var state = _view.Snapshot;
        if (state.State != NativeSceneViewState.Faulted || state.Failure is not { } failure)
        {
            return;
        }

        _failureReported = true;
        PresentationFailed?.Invoke(model, _adoptedSource, _adoptedRequest, failure);
    }

    /// <summary>Revokes the prior event's borrowed identities before a new attempt or retirement can invoke callbacks.</summary>
    private void ResetFailureObservation()
    {
        _adoptedModel = null;
        _adoptedSource = null;
        _adoptedRequest = 0;
        _adoptedOperation = 0;
        _adoptedCancellation = default;
        _failureReported = false;
    }

    /// <summary>Copies scalar state and exact document-reference equality without serializing geometry or pretending it was validated visually.</summary>
    private void RecordState(string kind)
    {
        if (_trace is null) return;
        var state = _view.Snapshot;
        _trace.Record(kind, new
        {
            state = state.State.ToString(), state.RequestIdentity, state.SceneIndex, state.SampleRevision,
            state.PresentedRevision, state.PresentationGeneration, state.PresentedCamera,
            state.IsSourceCurrent, state.IsPlaying, state.RetainedCleanupFailures,
            state.ClipIndex, state.Position, state.PlaybackIntervalEndSeconds, state.PlaybackLoop,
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
        ResetFailureObservation();
        _layoutCompletion?.TrySetCanceled();
        _input.ClickRequested -= OnClick;
        _input.StateChanged -= OnCameraChanged;
        _view.StateChanged -= OnStateChanged;
        List<Exception> failures = [];
        try { _cameraControls.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        try { _animationControls.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        try { _input.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        try { await _view.DisposeAsync(); RecordState("native-disposed"); }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count != 0) throw new AggregateException("Native Models retirement failed.", failures);
    }
}
