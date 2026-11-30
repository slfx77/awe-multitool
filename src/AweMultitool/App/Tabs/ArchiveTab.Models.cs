using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Archives;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Layout;

namespace AweMultitool;

/// <summary>Presents original GLBs and companion-resolved models through the native scene owner used by Models and Levels.</summary>
public sealed partial class ArchiveTab
{
    private readonly NativeScenePreview _nativeModelHost = new()
    {
        Visibility = Visibility.Collapsed,
        AutomationPrefix = "Archive.Native"
    };
    private readonly PresentationActivity _modelActivity;
    private NativeModelPresenter? _nativeModelPresenter;
    private ModelDocument? _modelDocument;
    private BrowserSnapshot? _modelSnapshot;
    private ArchiveCatalogEntry? _modelEntry;
    private int _modelPreviewVersion;
    private bool _modelSourceDetails;
    private Task _modelClearing = Task.CompletedTask;

    /// <summary>Whether this pane has completely released native owners before the window disposes its graphics device.</summary>
    internal bool NativeResourcesRetired { get; private set; }

    /// <summary>Borrows the window graphics and workflow services without creating another source or renderer.</summary>
    /// <param name="graphics">The window-owned graphics device retained until this pane's native retirement completes.</param>
    /// <exception cref="InvalidOperationException">The native viewer has already been configured.</exception>
    /// <exception cref="ObjectDisposedException">The pane has already retired.</exception>
    internal void EnableNativePreview(Direct3D12Graphics graphics)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_nativeModelPresenter is not null) throw new InvalidOperationException("Native Files preview was already configured.");
        _nativeModelPresenter = new NativeModelPresenter(_nativeModelHost, graphics, Workflow.Window,
            openSourceRecord: OpenModelSourceRecord);
        _nativeModelPresenter.SharedPresentationFailed += OnModelPresentationFailed;
        _nativeModelPresenter.SetPresentationActive(_modelActivity.IsActive);
    }

    /// <summary>Adopts one current normalized model without a temporary-path capture recipe or a second export implementation.</summary>
    /// <param name="preparation">The completed model appearance, including an explicit unsupported-capability reason.</param>
    /// <param name="entry">The exact original file or archive occurrence.</param>
    /// <param name="snapshot">The original browser source, separately retained by the native presenter on adoption.</param>
    /// <param name="version">The preview revision captured before materialization and import.</param>
    /// <param name="camera">The captured same-model camera for animation changes, or null for normal initial framing.</param>
    /// <param name="token">The source and selected-preview cancellation lifetime.</param>
    /// <returns>Completion after native admission; the caller still owns its materialized input.</returns>
    private async Task ShowModelPreviewAsync(ModelPreviewPreparation preparation, ArchiveCatalogEntry entry,
        BrowserSnapshot snapshot, int version, NativeSceneCameraState? camera, CancellationToken token)
    {
        await _modelClearing;
        token.ThrowIfCancellationRequested();
        if (!IsModelPreviewCurrent(entry, snapshot, version)) return;
        if (preparation.SharedScene is not { } scene)
        {
            if (preparation.NativeUnsupportedReason is { } reason)
                UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelUnsupported", reason);
            else UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelUnavailable");
            return;
        }
        if (_nativeModelPresenter is not { } presenter)
        {
            UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelUnavailable");
            return;
        }
        _modelDocument = scene;
        ShowModelAnimationControls(scene.SourceFormat);
        _modelSnapshot = snapshot;
        _modelEntry = entry;
        _modelPreviewVersion = version;
        _nativeModelHost.Visibility = Visibility.Visible;
        presenter.SetPresentationActive(_modelActivity.IsActive);
        var adopted = await presenter.TryShowAsync(scene, snapshot, preserveCamera: camera is not null, eyeHeight: null,
            retainedCamera: camera, captureCommand: null, mapCoordinates: null,
            animationTimeline: preparation.AnimationTimeline, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        if (!IsModelPreviewCurrent(entry, snapshot, version) || !ReferenceEquals(_modelDocument, scene)) return;
        if (adopted)
        {
            presenter.SetPresentationActive(_modelActivity.IsActive);
            UiText.Bind(_previewStatus, TextBlock.TextProperty,
                ArchiveAssetTypeHints.RequiresModelCompanions(entry) ? "Archive.PreparedModelReady" : "Archive.ModelReady");
        }
        else
        {
            var unsupported = presenter.ImportedUnsupportedReason;
            ClearModelPreview();
            if (unsupported is not null)
                UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelUnsupported", unsupported);
            else UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelUnavailable");
        }
    }

    /// <summary>Rejects delayed scene work after focus, mode, source or window ownership changes.</summary>
    /// <param name="entry">The original catalog record object.</param>
    /// <param name="snapshot">The retained browser generation.</param>
    /// <param name="version">The selected preview revision.</param>
    /// <returns>Whether this original occurrence still owns the native-preview slot.</returns>
    private bool IsModelPreviewCurrent(ArchiveCatalogEntry entry, BrowserSnapshot snapshot, int version) =>
        !_disposed && version == _previewVersion && _previewMode.SelectedIndex == 0 &&
        ReferenceEquals(_focused, entry) && ReferenceEquals(CurrentSelectionSnapshot(), snapshot) &&
        !snapshot.CancellationToken.IsCancellationRequested;

    /// <summary>Stops native animation when the retained viewport or any containing pane leaves presentation.</summary>
    private void OnModelPresentationInactive()
    {
        DismissModelShapePopup();
        _modelAnimationSearch.IsSuggestionListOpen = false;
        _modelAnimationMode.IsDropDownOpen = false;
        _nativeModelPresenter?.SetPresentationActive(false);
    }

    /// <summary>Restores the retained viewport without replaying stopped animation or rebuilding the scene.</summary>
    private void OnModelPresentationActive()
    {
        if (!_disposed) _nativeModelPresenter?.SetPresentationActive(true);
    }

    /// <summary>Publishes only the current scene's renderer failure; an obsolete failure cannot replace newer preview status.</summary>
    /// <param name="scene">The failed normalized document retained by the shared owner.</param>
    /// <param name="snapshot">Its original source snapshot.</param>
    /// <param name="requestIdentity">The shared native request identity.</param>
    /// <param name="failure">The original admission or rendering failure.</param>
    private void OnModelPresentationFailed(ModelDocument scene, BrowserSnapshot? snapshot, long requestIdentity, Exception failure)
    {
        if (_nativeModelPresenter is not { } presenter || snapshot is null ||
            !ReferenceEquals(_modelDocument, scene) || !ReferenceEquals(_modelSnapshot, snapshot) ||
            _modelEntry is not { } entry || !IsModelPreviewCurrent(entry, snapshot, _modelPreviewVersion) ||
            !presenter.IsCurrent(scene, snapshot, requestIdentity)) return;
        UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelFailed", failure.Message);
        Workflow.Window.ReportFailure(nameof(ArchiveTab), failure);
        ClearModelPreview();
    }

    /// <summary>Opens the picked node's original source facts in the existing details view without changing export checks.</summary>
    /// <param name="document">The shared source record for the exact inspected placement.</param>
    /// <param name="token">The presenter's current source and inspection lifetime.</param>
    private void OpenModelSourceRecord(StructuredDocument document, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_modelEntry is not { } entry || _modelSnapshot is not { } snapshot ||
            !IsModelPreviewCurrent(entry, snapshot, _modelPreviewVersion)) return;
        _modelSourceDetails = true;
        _details.UseSharedCatalog = true;
        _details.SetDocument(document, sourceCancellation: token);
        _detailsPanel.IsExpanded = true;
    }

    /// <summary>Revokes the selected model immediately, then drains native work before its shared source lease is released.</summary>
    private void ClearModelPreview()
    {
        DismissModelShapePopup();
        DismissModelAnimationControls();
        _modelDocument = null;
        _modelSnapshot = null;
        _modelEntry = null;
        _nativeModelHost.Visibility = Visibility.Collapsed;
        _details.UseSharedCatalog = false;
        if (_modelSourceDetails)
        {
            _modelSourceDetails = false;
            if (!_disposed && _focused is { } entry && CurrentSelectionSnapshot() is { } snapshot)
                _details.SetDocument(ArchiveDetailsPresentation.Create(entry, snapshot, snapshot.Generation),
                    sourceCancellation: snapshot.CancellationToken);
        }
        if (_nativeModelPresenter is { } presenter)
        {
            presenter.SetPresentationActive(false);
            _modelClearing = presenter.ClearAsync();
            Track(_modelClearing);
        }
    }

    /// <summary>Releases the shared native owner before window graphics disposal, including when other previews fail cleanup.</summary>
    /// <returns>Complete native retirement; failure keeps the window graphics-retirement gate closed.</returns>
    private async ValueTask DisposeModelPreviewAsync()
    {
        if (NativeResourcesRetired) return;
        DisposeModelShapeControls();
        _modelAnimationMode.SelectionChanged -= OnModelAnimationModeChanged;
        _modelAnimationSearch.TextChanged -= OnModelAnimationSearchChanged;
        _modelAnimationSearch.QuerySubmitted -= OnModelAnimationSubmitted;
        await _modelAnimationSearchJob.DisposeAsync();
        SetModelAnimationContext(null, null);
        if (_nativeModelPresenter is { } presenter)
        {
            presenter.SharedPresentationFailed -= OnModelPresentationFailed;
            await presenter.DisposeAsync();
        }
        else
        {
            _nativeModelHost.InspectionControls.Dispose();
            _nativeModelHost.CameraControls.Dispose();
            _nativeModelHost.AnimationControls.Dispose();
            _nativeModelHost.DiagnosticControls.Dispose();
            await _nativeModelHost.RenderControls.DisposeAsync();
            await _nativeModelHost.View.DisposeAsync();
        }
        NativeResourcesRetired = true;
    }
}
