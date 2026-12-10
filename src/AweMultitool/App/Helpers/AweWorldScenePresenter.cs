using System.Diagnostics.CodeAnalysis;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Core.Worlds;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Workflows;
using Slfx77.Multitool.WinUI.Worlds;

namespace AweMultitool;

/// <summary>Hosts the existing scene renderer inside Shared Maps while retaining AWE level playback and capture inputs.</summary>
internal sealed class AweWorldScenePresenter : IWorldScenePresenter
{
    private const float WalkEyeHeight = 200;
    private readonly NativeScenePreview _preview = new() { AutomationPrefix = "Maps.Level" };
    private readonly NativeModelPresenter _native;
    private WorldElementBridge? _elements;
    private InspectionTarget? _lastSelection;
    private (bool Ready, bool Preparing, Exception? Failure) _reportedState;
    private bool _hostSelection;
    private bool _settingPresentation;
    private bool _disposed;

    internal AweWorldScenePresenter(Direct3D12Graphics graphics, IWindowWorkflowServices window,
        Action<StructuredDocument, CancellationToken> openSourceRecord)
    {
        _native = new NativeModelPresenter(_preview, graphics, window, openSourceRecord: openSourceRecord);
        SettingsPanel = _preview.DetachCameraControls();
        _preview.View.StateChanged += NativeStateChanged;
    }

    public FrameworkElement View => _preview;
    public FrameworkElement? SettingsPanel { get; }
    public WorldScenePresentation? Presentation { get; private set; }
    public bool IsReady => Presentation is not null &&
        _preview.View.Snapshot is { State: NativeSceneViewState.Presented, IsSourceCurrent: true };
    public bool IsPreparing => Presentation is not null && (_settingPresentation ||
        _preview.View.Snapshot.State is NativeSceneViewState.Preparing or NativeSceneViewState.Prepared);
    public Exception? Failure { get; private set; }
    public IWorldElementTargets? Elements => _elements;
    public InspectionTarget? SelectedTarget => _lastSelection;
    public ulong? SelectedElementId => _elements is not null && _elements.TryGetElementId(_lastSelection, out var id) ? id : null;

    public event EventHandler? SelectionChanged;
    public event EventHandler? StateChanged;

    internal bool TryReadSourceRecord(out StructuredDocument? details, out CancellationToken token) =>
        _native.TryReadSourceRecord(_preview.View.Inspection, out details, out token);

    public async Task<bool> SetPresentationAsync(WorldScenePresentation presentation, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);
        if (presentation.Document.Content is not AweWorldLevel level || level.Preview.Preparation.SharedScene is not { } model)
        {
            return false;
        }

        Presentation = presentation;
        Failure = null;
        _elements = null;
        _lastSelection = null;
        _settingPresentation = true;
        PublishState();
        try
        {
            var command = new NativeCaptureCommand(level.Source.Path, LevelsTab.CaptureOptionsFor(level.Source, level.Options));
            var shown = await _native.TryShowAsync(model, level.Snapshot, false, WalkEyeHeight, null, command,
                presentation.Document.Coordinates, level.Preview.Timeline, level.Preview.Composition, cancellationToken);
            if (!shown && ReferenceEquals(Presentation, presentation) && !cancellationToken.IsCancellationRequested)
            {
                Failure = _preview.View.Snapshot.Failure ??
                    new InvalidDataException(_native.ImportedUnsupportedReason ?? "The native viewer could not prepare this level.");
            }
            return shown;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            if (ReferenceEquals(Presentation, presentation))
            {
                _settingPresentation = false;
                PublishState();
            }
        }
    }

    public async Task ClearAsync()
    {
        Presentation = null;
        _settingPresentation = false;
        Failure = null;
        _elements = null;
        _lastSelection = null;
        await _native.ClearAsync();
        PublishState();
    }

    public void SetPresentationActive(bool active) => _native.SetPresentationActive(active);
    public CameraNavigationState? CaptureCamera() => _native.CaptureCameraState()?.Camera;

    public bool TryApplyCamera(CameraNavigationState camera) => IsReady && _native.TryApplyCamera(camera);

    public bool SelectElement(ulong? elementId)
    {
        var elements = _elements;
        InspectionTarget? target = null;
        if (elementId is { } id && (elements is null || !elements.TryGetTarget(id, out target)))
        {
            return false;
        }

        _hostSelection = true;
        try
        {
            if (elementId is null)
            {
                _preview.View.ClearInspection();
            }
            else if (elements is not null && target is not null)
            {
                if (!_preview.View.TryRestoreInspection(elements.NativeDomain,
                        new InspectionTarget(elements.NativeDomain, target.OccurrenceIndex)))
                {
                    return false;
                }
            }

            RefreshSelection();
            return true;
        }
        finally
        {
            _hostSelection = false;
        }
    }

    public bool NavigateToElement(ulong elementId) =>
        IsReady && SelectElement(elementId) && _native.TryFrameSelection();

    public async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            Presentation = null;
            _preview.View.StateChanged -= NativeStateChanged;
            _elements = null;
            _lastSelection = null;
        }
        await _native.DisposeAsync();
    }

    private void NativeStateChanged(object? sender, EventArgs e)
    {
        if (Presentation is not { } presentation || presentation.Document.Content is not AweWorldLevel level ||
            _preview.View.Snapshot is not { IsSourceCurrent: true } state ||
            !ReferenceEquals(state.Document, level.Preview.Preparation.SharedScene))
        {
            return;
        }

        Failure = state.Failure;
        RefreshSelection();
        PublishState();
    }

    private void PublishState()
    {
        var state = (IsReady, IsPreparing, Failure);
        if (state != _reportedState)
        {
            _reportedState = state;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RefreshSelection()
    {
        if (Presentation is not { } presentation || presentation.Document.Content is not AweWorldLevel level)
        {
            return;
        }

        var selection = _preview.View.Inspection;
        if (selection.Domain is not { } nativeDomain)
        {
            _elements = null;
        }
        else if (!ReferenceEquals(_elements?.NativeDomain, nativeDomain))
        {
            _elements = new WorldElementBridge(nativeDomain, presentation.Entry, level.Snapshot.Generation);
        }
        var target = _elements?.ToWorldTarget(selection.SelectedTarget);
        if (Equals(target, _lastSelection))
        {
            return;
        }

        _lastSelection = target;
        if (!_hostSelection)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class WorldElementBridge(InspectionDomain nativeDomain, WorldEntry entry, long generation)
        : IWorldElementTargets
    {
        internal InspectionDomain NativeDomain { get; } = nativeDomain;
        public InspectionDomain Domain { get; } = new(nativeDomain.SourceIdentity, generation, entry,
            nativeDomain.ProviderIdentity, nativeDomain.GranularityIdentity, nativeDomain.TargetCount);

        internal InspectionTarget? ToWorldTarget(InspectionTarget? nativeTarget) =>
            nativeTarget is not null && ReferenceEquals(nativeTarget.Domain, NativeDomain)
                ? new InspectionTarget(Domain, nativeTarget.OccurrenceIndex)
                : null;

        public bool TryGetTarget(ulong elementId, [NotNullWhen(true)] out InspectionTarget? target)
        {
            // This source's original render occurrences already form a dense, per-entry identity space.
            target = elementId > 0 && elementId <= (ulong)Domain.TargetCount
                ? new InspectionTarget(Domain, checked((int)(elementId - 1)))
                : null;
            return target is not null;
        }

        public bool TryGetElementId(InspectionTarget? target, out ulong elementId)
        {
            if (target is null || !ReferenceEquals(target.Domain, Domain))
            {
                elementId = 0;
                return false;
            }
            elementId = (ulong)target.OccurrenceIndex + 1;
            return true;
        }
    }
}
