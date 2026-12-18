using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Connects model and recursive container export checks without changing the selected preview.</summary>
public sealed partial class ModelsTab
{
    private ModelCheckSelection? _modelChecks;
    private BrowserSnapshot? _modelCheckSnapshot;
    private CancellationTokenSource? _modelCheckLifetime;
    private CancellationTokenRegistration _modelCheckRetirement;
    private readonly Dictionary<ListRow, ModelCheckSource> _modelCheckSources = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ModelEntry, ModelPreviewRequest> _modelCheckRequests = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether check commands still address the admitted folder or independent direct-file catalog.</summary>
    private bool HasCurrentModelChecks => !_disposed && _modelChecks is not null &&
        _modelCheckLifetime is { IsCancellationRequested: false } &&
        (_modelCheckSnapshot is null || _folder?.IsCurrent(_modelCheckSnapshot) == true);

    /// <summary>Registers every scanned model, including descendants whose container has never been expanded.</summary>
    /// <param name="cancellationToken">The existing folder lifetime, or an uncancelable direct-file source.</param>
    /// <remarks>Only metadata is retained. This method never reads a model payload or creates another browser session.</remarks>
    private void InitializeModelChecks(CancellationToken cancellationToken)
    {
        ResetModelChecks();
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = _modelRoot is null ? null : Workflow.Workspace.Session.Current;
        if (_modelRoot is not null && (snapshot is null || snapshot.CancellationToken != cancellationToken)) return;
        var sources = new List<ModelCheckSource>();
        foreach (var row in _all)
        {
            IReadOnlyList<ModelEntry> models = row is ContainerEntry container ? container.CachedChildren : [(ModelEntry)row];
            var requests = models.Select(CaptureBatchModel).ToArray();
            var path = row is ContainerEntry group ? group.Path : ((ModelEntry)row).Path;
            var source = new ModelCheckSource(path, requests);
            sources.Add(source);
            _modelCheckSources.Add(row, source);
            for (var index = 0; index < models.Count; index++)
            {
                var model = models[index];
                _modelCheckRequests.Add(model, requests[index]);
                if (!ReferenceEquals(model, row)) _modelCheckSources.Add(model, source);
            }
        }
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var checks = new ModelCheckSelection(snapshot?.Source.Id ?? $"direct-model:{Guid.NewGuid():N}",
                snapshot?.Source.PathComparer ?? StringComparer.OrdinalIgnoreCase, sources, lifetime.Token);
            _modelChecks = checks;
            _modelCheckSnapshot = snapshot;
            _modelCheckLifetime = lifetime;
            _modelCheckRetirement = lifetime.Token.Register(() => DispatcherQueue.TryEnqueue(() =>
            {
                if (!_disposed && ReferenceEquals(_modelChecks, checks)) ResetModelChecks();
            }));
            foreach (var tile in _tiles.Values) BindModelCheck(tile);
            RefreshModelChecks();
        }
        catch
        {
            if (ReferenceEquals(_modelCheckLifetime, lifetime)) ResetModelChecks();
            else lifetime.Dispose();
            throw;
        }
    }

    /// <summary>Captures the existing batch conversion defaults and exact OMT directory occurrence.</summary>
    /// <param name="model">A scanned leaf independent of current preview animation and collision controls.</param>
    /// <returns>The immutable source request used by both existing all-model and checked export.</returns>
    private static ModelPreviewRequest CaptureBatchModel(ModelEntry model) =>
        new(model.Source, model.Path, model.DisplayName, model.ChunkId, PrepareNativeGlb: false,
            OmtDirectoryOrdinal: model.OmtDirectoryOrdinal);

    /// <summary>Detaches stale callbacks before releasing rules; already admitted exports retain their own capture and lease.</summary>
    private void ResetModelChecks()
    {
        _modelCheckRetirement.Dispose();
        var lifetime = _modelCheckLifetime;
        _modelCheckLifetime = null;
        _modelChecks = null;
        _modelCheckSnapshot = null;
        foreach (var tile in _tiles.Values) tile.ClearExportCheck();
        _modelCheckSources.Clear();
        _modelCheckRequests.Clear();
        lifetime?.Cancel();
        lifetime?.Dispose();
        ExportCheckedButton.IsEnabled = false;
        ClearChecksButton.IsEnabled = false;
        SearchToolbar.Results.SelectVisible.IsEnabled = false;
        SearchToolbar.Results.SelectVisible.IsChecked = false;
        if (!_disposed) UiText.Bind(SearchToolbar.Results.CheckedStatus, TextBlock.TextProperty, "Models.Checks.Count", 0);
    }

    /// <summary>Delegates a retained row's check state to Shared while keeping thumbnail recipes independent.</summary>
    /// <param name="tile">The current leaf or container adapter; obsolete recipes have their callbacks removed.</param>
    private void BindModelCheck(ModelThumbnailTile tile)
    {
        if (_modelChecks is not { } checks || !HasCurrentModelChecks ||
            !_modelCheckSources.TryGetValue(tile.Row, out var source)) return;
        if (tile.Row is ContainerEntry)
        {
            tile.BindExportGroupCheck(
                () => ReferenceEquals(_modelChecks, checks) && HasCurrentModelChecks ? checks.GetState(source) : false,
                value => ChangeModelChecks(current =>
                {
                    if (ReferenceEquals(current, checks)) current.SetChecked(source, value);
                }));
            return;
        }
        var request = _modelCheckRequests[(ModelEntry)tile.Row];
        tile.BindExportCheck(
            () => ReferenceEquals(_modelChecks, checks) && HasCurrentModelChecks && checks.IsChecked(source, request),
            value => ChangeModelChecks(current =>
            {
                if (ReferenceEquals(current, checks)) current.SetChecked(source, request, value);
            }));
    }

    /// <summary>Refreshes mixed container checks and full checked totals without altering selection, expansion or artwork.</summary>
    private void RefreshModelChecks()
    {
        var current = HasCurrentModelChecks;
        foreach (var tile in _tiles.Values) tile.RefreshExportCheck();
        var count = current ? _modelChecks!.SelectedCount : 0;
        ExportCheckedButton.IsEnabled = !_exportActions.IsBusy && count > 0;
        ClearChecksButton.IsEnabled = current && _modelCheckRequests.Count > 0;
        UiText.Bind(SearchToolbar.Results.CheckedStatus, TextBlock.TextProperty, "Models.Checks.Count", count);
        int shown = 0, on = 0;
        if (current)
        {
            foreach (var tile in VisibleModelTiles)
            {
                if (tile.Row is not ModelEntry model) continue;
                shown++;
                if (_modelChecks!.IsChecked(_modelCheckSources[tile.Row], _modelCheckRequests[model])) on++;
            }
        }
        var box = SearchToolbar.Results.SelectVisible;
        box.IsEnabled = shown > 0;
        box.IsChecked = on == 0 ? false : on == shown ? true : null;
        RefreshExportAvailability();
    }

    /// <summary>Contains native check mutations and invalidates callbacks when their original source has retired.</summary>
    /// <param name="change">One exact group or occurrence mutation on the owning UI thread.</param>
    private void ChangeModelChecks(Action<ModelCheckSelection> change)
    {
        if (!HasCurrentModelChecks) return;
        try { change(_modelChecks!); RefreshModelChecks(); }
        catch (OperationCanceledException) when (!HasCurrentModelChecks) { ResetModelChecks(); }
        catch (Exception error) { Report(error, _catalogStatus); }
    }

    /// <summary>Initializes a mixed check when its attached null state equals the native property's default.</summary>
    /// <param name="sender">The realized native checkbox.</param><param name="args">Its loaded notification.</param>
    private void ModelCheck_Loaded(object sender, RoutedEventArgs args)
    {
        if (!_disposed && sender is CheckBox box) ModelGallery.InitializeExportCheck(box);
    }

    /// <summary>Applies a native check independently of list focus and restores the committed aggregate state.</summary>
    /// <param name="sender">The current model or container checkbox.</param><param name="args">Its user activation.</param>
    private void ModelCheck_Click(object sender, RoutedEventArgs args)
    {
        if (!_disposed && sender is CheckBox box) ModelGallery.ApplyExportCheck(box);
    }

    /// <summary>
    ///     Checks the shown models, or clears them when all are checked; a collapsed container is not included.
    /// </summary>
    /// <param name="sender">The results' Select visible box.</param><param name="args">Its user activation.</param>
    private void CheckVisible_Click(object sender, RoutedEventArgs args)
    {
        if (!HasCurrentModelChecks)
        {
            RefreshModelChecks();
            return;
        }
        var shown = VisibleModelTiles.Where(tile => tile.Row is ModelEntry).Select(tile =>
            (_modelCheckSources[tile.Row], _modelCheckRequests[(ModelEntry)tile.Row])).ToArray();
        var check = !shown.All(item => _modelChecks!.IsChecked(item.Item1, item.Item2));
        ChangeModelChecks(checks => checks.SetChecked(shown, check));
    }

    /// <summary>Clears all explicit and recursive rules while retaining preview focus and browser visibility.</summary>
    /// <param name="sender">The clear-checks command.</param><param name="args">Its user activation.</param>
    private void ClearChecks_Click(object sender, RoutedEventArgs args) => ChangeModelChecks(static checks => checks.Clear());

    /// <summary>Starts a source-retained checked export through the existing serialized model job.</summary>
    /// <param name="sender">The checked-export command.</param><param name="args">Its user activation.</param>
    private void ExportChecked_Click(object sender, RoutedEventArgs args) => BeginExport(ExportCheckedModelsAsync);

    /// <summary>Converts the checked source occurrences with the same options and Shared operation as focused conversion.</summary>
    /// <param name="sender">The native checked-conversion command.</param><param name="args">Its activation event.</param>
    private void ConvertCheckedSource_Click(object sender, RoutedEventArgs args) => BeginExport(ConvertCheckedSourcesAsync);

    /// <summary>Captures exact input identities, options and source ownership before destination selection.</summary>
    /// <param name="status">The independent action authority retained by the pane's shutdown owner.</param>
    /// <returns>Completion after Shared conversion and returned-resource retirement, including partial outcomes.</returns>
    private async Task ConvertCheckedSourcesAsync(IWindowWorkflowServices status)
    {
        ModelExportInputOwner? inputOwner = null;
        try
        {
            if (!HasCurrentModelChecks) return;
            var selected = _modelChecks!.CaptureSelected();
            if (selected.Count == 0) return;
            var options = SourceConversionOptions.CaptureOptions();
            var units = SourceMetersPerUnit.Value;
            if (!double.IsFinite(units) || units <= 0)
            {
                status.SetStatusResource("Models.SourceConversion.InvalidUnits");
                SourceMetersPerUnit.Focus(FocusState.Programmatic);
                return;
            }
            var revision = _exportRequestRevision;
            var snapshot = _modelCheckSnapshot;
            var reportSource = Workflow.Workspace.Session.Current;
            var sourceCancellation = _modelSourceCancellation;
            var catalogCancellation = _modelCheckLifetime!.Token;
            var physicalRoot = snapshot is null ? Path.GetDirectoryName(Path.GetFullPath(selected[0].Path))!
                : Workflow.Workspace.Folder;
            if (physicalRoot is null) return;
            var lease = snapshot?.AcquireLease();
            var independent = lease is null ? new FolderAssetSource(physicalRoot) : null;
            inputOwner = new ModelExportInputOwner((IAsyncDisposable?)lease ?? independent!);
            var source = new CheckedModelConversionSource(lease?.Snapshot.Source ?? independent!);
#pragma warning disable CA2000 // The export job takes the ordered adapter/source owner; the finally block retires it if transfer does not occur.
            inputOwner = new ModelExportInputOwner(source, inputOwner);
#pragma warning restore CA2000
            var inputs = await Task.Run(() => CheckedModelConversion.Capture(source, physicalRoot, selected,
                catalogCancellation), catalogCancellation);
            if (catalogCancellation.IsCancellationRequested ||
                !CanPublishModelExportReport(revision, reportSource, sourceCancellation)) return;
            var folder = await PickFolderAsync();
            if (folder is null || catalogCancellation.IsCancellationRequested ||
                !CanPublishModelExportReport(revision, reportSource, sourceCancellation)) return;

            var request = ModelWorkflow.CreateConversionRequest(inputs, folder, options, units,
                cancellationToken: CancellationToken.None);
            ModelConvertResult? completed = null;
            var captions = new ExportStatusText<ModelExportJobRequest, bool>(
                _ => DocumentText.Resource("Models.SourceConversion.Preparing"),
                _ => DocumentText.Resource("Models.SourceConversion.Preparing"),
                (job, _) => SourceConversionCaption(completed, job.CancellationRequested));
            SourceConversionReport.Text = string.Empty;
            var exportRequest = new ModelExportJobRequest(request, result => completed = result, inputOwner);
            var transferred = inputOwner;
            inputOwner = null;
            try
            {
                await RunModelExportAsync([exportRequest], captions, transferred);
            }
            finally
            {
                if (completed is not null && !catalogCancellation.IsCancellationRequested &&
                    CanPublishModelExportReport(revision, reportSource, sourceCancellation))
                {
                    using var report = new StringWriter(CultureInfo.InvariantCulture);
                    ModelConvertTextFormatter.Write(report, completed, CancellationToken.None);
                    SourceConversionReport.Text = report.ToString();
                }
            }
        }
        catch (OperationCanceledException) when (!HasCurrentModelChecks || _disposed || Workflow.IsClosing)
        {
            // Obsolete catalog preparation has no current pane or admitted job to update.
        }
        catch (Exception error) when (!_disposed) { Report(error, status); }
        finally
        {
            if (inputOwner is not null) await RetireModelInputOwnerAsync(inputOwner);
        }
    }

    /// <summary>Captures checked occurrences and source ownership before the destination picker can yield.</summary>
    /// <param name="status">The export authority, which remains independent of later preview changes.</param>
    /// <returns>Completion after the captured requests finish or fail individually and their source lease retires.</returns>
    private async Task ExportCheckedModelsAsync(IWindowWorkflowServices status)
    {
        ModelExportInputOwner? inputOwner = null;
        try
        {
            if (!HasCurrentModelChecks) return;
            var lease = _modelCheckSnapshot?.AcquireLease();
#pragma warning disable CA2000 // ExportModelsAsync takes this owner; the finally block retires any untransferred owner, retaining failed cleanup for retry.
            if (lease is not null) inputOwner = new ModelExportInputOwner(lease);
#pragma warning restore CA2000
            var requests = _modelChecks!.CaptureSelected();
            if (requests.Count == 0) return;
            var root = _modelRoot;
            var transferred = inputOwner;
            inputOwner = null;
            await ExportModelsAsync(requests, root, status, transferred);
        }
        catch (OperationCanceledException) when (!HasCurrentModelChecks) { if (!_disposed) ResetModelChecks(); }
        catch (Exception error) when (!_disposed) { Report(error, status); }
        finally
        {
            if (inputOwner is not null) await RetireModelInputOwnerAsync(inputOwner);
        }
    }
}
