using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Direct3D12;

namespace AweMultitool;

/// <summary>Adapts recovered geometry to the same native camera, inspection and graphics owner as Files.</summary>
public sealed partial class RecoveryTab
{
    private NativeModelPresenter? _shapePresenter;
    private ModelDocument? _shapeDocument;
    private RecoveryAssetRow? _shapeRow;
    private Task? _shapeDisposal;
    private bool _shapeReady;
    private bool _shapeFailed;

    /// <summary>Whether the native preview has completely retired before the window releases its graphics device.</summary>
    internal bool NativeResourcesRetired { get; private set; }

    /// <summary>Borrows window graphics without opening a source or inventing an Explore browser lease.</summary>
    /// <param name="graphics">The window-owned device, retained until native preview disposal completes.</param>
    /// <exception cref="InvalidOperationException">The pane is unbound or native presentation was already configured.</exception>
    /// <exception cref="ObjectDisposedException">The pane has retired.</exception>
    internal void EnableNativePreview(Direct3D12Graphics graphics)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_shapePresenter is not null) throw new InvalidOperationException("Native Recovery preview was already configured.");
        var context = _context ?? throw new InvalidOperationException("Recovery has not been bound to its window.");
        // Long localized commands scroll above a usable surface instead of squeezing it out of the card.
        ShapePreview.View.MinHeight = 160;
        _shapePresenter = new NativeModelPresenter(ShapePreview, graphics, context.Window);
        _shapePresenter.SharedPresentationFailed += OnShapePreviewFailed;
        _shapePresenter.SetPresentationActive(_previewActivity is { IsActive: true });
    }

    /// <summary>Retains original range reads and native adoption inside the same latest-selection job.</summary>
    /// <param name="row">The exact selected candidate and owning scan.</param>
    /// <param name="request">The original handle, range and provenance captured before preparation.</param>
    /// <param name="version">The selection lifetime checked before and after every asynchronous admission.</param>
    /// <returns>Completion after preparation and native adoption, including canceled or obsolete attempts.</returns>
    private async Task PrepareShapePreviewAsync(RecoveryAssetRow row, CarvedShapePreviewRequest request, int version)
    {
        try
        {
            await _previewRetirement;
            if (!CanPreview(row, version)) return;
            if (_shapePresenter is not { } presenter)
                throw new LocalizedPreviewException("Recovery.Preview.ShapeUnavailable");
            UiText.Bind(PreviewStatus, TextBlock.TextProperty, "Recovery.Preview.ShapeLoading");
            PreviewStatus.Visibility = Visibility.Visible;
            var job = _previewJob ??= new LatestOnlyJob(maximumConcurrency: 1);
            await job.RunOnContextAsync(async token =>
            {
                var scene = await AweOperations.PrepareCarvedShapeAsync(request, token);
                token.ThrowIfCancellationRequested();
                if (!CanPreview(row, version)) return false;
                _shapeDocument = scene;
                _shapeRow = row;
                _shapeFailed = false;
                ImagePreview.Visibility = Visibility.Collapsed;
                ShapePreview.Visibility = Visibility.Visible;
                presenter.SetPresentationActive(_previewActivity is { IsActive: true });
                var accepted = await presenter.TryShowAsync(scene, snapshot: null, captureCommand: null,
                    cancellationToken: token);
                token.ThrowIfCancellationRequested();
                if (!CanPreview(row, version)) return false;
                if (!accepted)
                {
                    var reason = presenter.ImportedUnsupportedReason;
                    await RetireShapePreviewAsync();
                    if (reason is not null) throw new NotSupportedException(reason);
                    throw new LocalizedPreviewException("Recovery.Preview.ShapeUnavailable");
                }
                return true;
            }, accepted =>
            {
                if (!accepted || _shapeFailed || !CanPreview(row, version)) return;
                _shapeReady = true;
                _previewRow = row;
                UiText.Bind(PreviewStatus, TextBlock.TextProperty, "Recovery.Preview.ShapeReady");
            });
        }
        catch (Exception error)
        {
            if (CanPreview(row, version)) PresentPreviewFailure(error);
        }
    }

    /// <summary>Invalidates old geometry and delegates source/GPU retirement before another preview can publish.</summary>
    /// <returns>The complete native clear or shutdown task, retained by the scan's existing preview drain.</returns>
    private Task RetireShapePreviewAsync()
    {
        _shapeReady = false;
        if (_shapeRow is not null && ReferenceEquals(_previewRow, _shapeRow)) _previewRow = null;
        _shapeDocument = null;
        _shapeRow = null;
        var retirement = _disposed
            ? _shapeDisposal ??= DisposeShapePreviewAsync()
            : _shapePresenter?.ClearAsync() ?? Task.CompletedTask;
        try
        {
            _shapePresenter?.SetPresentationActive(false);
            ShapePreview.Visibility = Visibility.Collapsed;
        }
        catch (Exception error) { return Task.WhenAll(retirement, Task.FromException(error)); }
        return retirement;
    }

    /// <summary>Releases retained native controls even when graphics initialization never reached Recovery.</summary>
    /// <returns>Complete retirement; failure deliberately keeps the window's graphics-release gate closed.</returns>
    private async Task DisposeShapePreviewAsync()
    {
        if (_shapePresenter is { } presenter)
        {
            presenter.SharedPresentationFailed -= OnShapePreviewFailed;
            await presenter.DisposeAsync();
        }
        else
        {
            ShapePreview.InspectionControls.Dispose();
            ShapePreview.CameraControls.Dispose();
            ShapePreview.AnimationControls.Dispose();
            ShapePreview.DiagnosticControls.Dispose();
            await ShapePreview.RenderControls.DisposeAsync();
            await ShapePreview.View.DisposeAsync();
        }
        NativeResourcesRetired = true;
    }

    /// <summary>Reports only the current native source, retaining scan and export ownership after rendering failure.</summary>
    /// <param name="scene">The exact prepared scene reported by the shared owner.</param>
    /// <param name="snapshot">Null for this independent Recovery input.</param>
    /// <param name="requestIdentity">The actual native request checked by the presenter.</param>
    /// <param name="failure">The original admission or rendering failure.</param>
    private void OnShapePreviewFailed(ModelDocument scene, BrowserSnapshot? snapshot, long requestIdentity, Exception failure)
    {
        if (_disposed || !ReferenceEquals(scene, _shapeDocument) || _shapeRow is not { } row ||
            !ReferenceEquals(row, _selected) || row.Source is not { } source ||
            _scanResult is not { } scan || !scan.Sources.Contains(source) ||
            _shapePresenter is not { } presenter || !presenter.IsCurrent(scene, snapshot, requestIdentity)) return;
        _shapeFailed = true;
        _shapeReady = false;
        _previewRow = null;
        PresentPreviewFailure(failure);
    }
}
