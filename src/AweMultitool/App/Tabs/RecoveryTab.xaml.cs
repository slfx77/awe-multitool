using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>Scans, previews and exports independent recovered OMT occurrences without changing Explore.</summary>
/// <remarks>One explicit scan owns its open files until replacement or shutdown. Navigation and display-language
/// changes retain the current findings and job; scanning never creates output or starts playback.</remarks>
public sealed partial class RecoveryTab : UserControl, IAsyncDisposable
{
    private readonly OwnedPreparation<CarveScanResult> _scanPreparation = new();
    private string _offeredInput = string.Empty;
    private readonly List<Exception> _retirementFailures = [];
    private readonly ExclusiveWorkflowOperation _actions;
    private WindowWorkflowContext? _context;
    private ExportJobPresenter<RecoveryExportItem, OperationAttempt<bool>>? _export;
    private CarveScanResult? _scanResult;
    private IReadOnlyList<RecoveryAssetRow> _rows = [];
    private RecoveryAssetRow? _selected;
    private Task? _disposeTask;
    private Task? _disposeRetryTask;
    private Task? _disposePrerequisites;
    private bool _disposeContinuationEligible;
    private bool _disposeFinalReleaseStarted;
    private bool _projecting;
    private bool _disposed;

    /// <summary>Gets whether every source prerequisite retired and the original scan disposal completed successfully.</summary>
    /// <remarks>Final control cleanup has a separate outcome; stopped admission prevents any new source owners.</remarks>
    internal bool SourceOwnersRetired => _disposeFinalReleaseStarted && _scanResult is null;

    /// <summary>Creates retained native controls without reading a source, writing output or acquiring window services.</summary>
    public RecoveryTab()
    {
        _actions = new ExclusiveWorkflowOperation(RefreshAvailability, RefreshAvailability, PresentFailure);
        InitializeComponent();
        InitializePreview();
        InitializeResultTable();
        InitializeRecoveryThumbnails();
        SearchToolbar.SearchChanged += OnSearchChanged;
        SearchToolbar.SettingsFailed += OnRecoveryViewSettingsFailed;
    }

    /// <summary>Borrows the owning window's pickers and display services once, without observing its Explore workspace.</summary>
    /// <param name="context">The retained Recovery pane's window context.</param>
    /// <exception cref="ArgumentNullException">The context is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane has retired.</exception>
    /// <exception cref="InvalidOperationException">A different context is already bound.</exception>
    internal void Bind(WindowWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_context, context)) return;
        if (_context is not null) throw new InvalidOperationException("Recovery is already bound to a window.");
        _context = context;
        var localization = context.Window.Localization;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, localization);
        foreach (var header in ResultTableHeader.Children.OfType<Button>())
        {
            localization.BindKeys(header, UiText.GetResources(header));
        }
        foreach (var item in KindBox.Items.OfType<ComboBoxItem>())
            localization.BindChoice(item, "Recovery.Kind." + (string)item.Tag);
        _viewSettingsInitialization = InitializeRecoveryViewSettingsAsync(context);
        Workspace.Initialize(localization, "Recovery.Results", "Recovery.DetailsTitle", "Recovery");
        localization.Language.Changed += OnLanguageChanged;
        _export = new ExportJobPresenter<RecoveryExportItem, OperationAttempt<bool>>(
            new RecoverableOperation<RecoveryExportItem, bool>(new RecoveryExportOperation(), IsExpectedFailure),
            ExportProgress, ExportStatus, CancelExportButton, localization,
            static attempt => attempt.IsSuccess && attempt.Value);
        RefreshAvailability();
    }

    /// <summary>Names the open source as the place to look in, unless the user chose another place.</summary>
    /// <param name="path">The open folder or container, or null.</param>
    internal void OfferInput(string? path)
    {
        if (_disposed || string.IsNullOrEmpty(path) ||
            !string.Equals(InputPath.Text.Trim(), _offeredInput, StringComparison.Ordinal))
        {
            return;
        }

        InputPath.Text = _offeredInput = path;
    }

    /// <summary>Whether this independent workflow can admit another source, picker or export action.</summary>
    private bool CanStart => !_disposed && !_actions.IsBusy && _context is { IsClosing: false };

    /// <summary>Opens the owning window's file picker without publishing the choice to Explore.</summary>
    /// <param name="sender">The native file selection command.</param><param name="e">The activation event.</param>
    private async void PickFile_Click(object sender, RoutedEventArgs e) => await RunExclusiveAsync(async () =>
    {
        if (_context is not { IsClosing: false } context) return;
        var path = await context.Window.PickFileAsync([".omt"]);
        if (!_disposed && !context.IsClosing && path is not null) InputPath.Text = path;
    });

    /// <summary>Chooses the independent recursive OMT input directory through the owning native window.</summary>
    /// <param name="sender">The directory selection command.</param><param name="e">The activation event.</param>
    private async void PickDirectory_Click(object sender, RoutedEventArgs e) => await RunExclusiveAsync(async () =>
    {
        if (_context is not { IsClosing: false } context) return;
        var path = await context.Window.PickFolderAsync();
        if (!_disposed && !context.IsClosing && path is not null) InputPath.Text = path;
    });

    /// <summary>Chooses an output folder without creating it, scanning it or changing the selected input.</summary>
    /// <param name="sender">The native destination command.</param><param name="e">The activation event.</param>
    private async void PickOutput_Click(object sender, RoutedEventArgs e) => await RunExclusiveAsync(async () =>
    {
        if (_context is not { IsClosing: false } context) return;
        var path = await context.Window.PickFolderAsync();
        if (!_disposed && !context.IsClosing && path is not null) OutputPath.Text = path;
    });

    /// <summary>Captures the source and options before admitting a read-only portable scan.</summary>
    /// <param name="sender">The explicit scan command.</param><param name="e">The activation event.</param>
    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStart) return;
        var input = InputPath.Text.Trim();
        if (input.Length == 0)
        {
            UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.InputRequired");
            return;
        }
        var kind = (KindBox.SelectedItem as ComboBoxItem)?.Tag as string;
        CarvedKind? filter = kind switch
        {
            "Wave" => CarvedKind.Wave,
            "Canvas" => CarvedKind.Canvas,
            "Shape" => CarvedKind.Shape,
            _ => null
        };
        var request = new CarveScanRequest(input, filter, IncludeAllBox.IsChecked == true);
        await RunExclusiveAsync(() => ScanAsync(request));
    }

    /// <summary>Retires the preceding scan only after serialized exports finish, then retains the replacement handles.</summary>
    /// <param name="request">The immutable input path and explicitly selected candidate policy.</param>
    /// <returns>Completion after scan publication or cancellation and all unadmitted input cleanup.</returns>
    private async Task ScanAsync(CarveScanRequest request)
    {
        ScanProgress.Visibility = Visibility.Visible;
        UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.Scanning", request.Input);
        try
        {
            var previous = _scanResult;
            _thumbnailScan = null;
            ReplaceResultRows([]);
            DetailsPane.Clear();
            await RetirePreviewAsync(clear: true);
            await RetireRecoveryThumbnailsAsync();
            await _thumbnailScaleRefresh;
            if (previous is not null) await previous.DisposeAsync();
            _scanResult = null;
            if (_disposed || _context!.IsClosing) return;
            _export?.ClearPresentation();
            CancelScanButton.Visibility = Visibility.Visible;
            var accepted = await _scanPreparation.RunAsync(
                token => AweOperations.ScanCarvedAsync(request, token), result => _scanResult = result);
            if (_disposed || _context.IsClosing) return;
            if (!accepted)
            {
                UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.ScanCancelled");
                return;
            }
            var result = _scanResult!;
            var catalog = _context.Window.Localization.Language.Catalog;
            var rows = new List<RecoveryAssetRow>();
            foreach (var source in result.Sources)
                foreach (var asset in source.Assets)
                    rows.Add(new RecoveryAssetRow(source, asset, rows.Count, catalog) { ThumbnailScan = result });
            foreach (var failure in result.Failures)
                rows.Add(new RecoveryAssetRow(failure.SourcePath, failure.Error.Message, rows.Count, catalog));
            _thumbnailScan = result;
            ReplaceResultRows(rows);
            UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.ScanComplete",
                result.Sources.Sum(source => source.Assets.Count), result.Sources.Count, result.Failures.Count,
                result.Sources.Sum(source => source.DuplicateCount), result.Sources.Sum(source => source.SilentCount),
                result.Sources.Sum(source => source.OrphanedBytes));
        }
        finally
        {
            if (!_disposed)
            {
                ScanProgress.Visibility = Visibility.Collapsed;
                CancelScanButton.Visibility = Visibility.Collapsed;
            }
        }
    }

    /// <summary>Exports the exact selected candidate using the retained scan source and captured destination.</summary>
    /// <param name="sender">The selected export command.</param><param name="e">The activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStart || _selected is not { Asset: not null } selected) return;
        await RunExclusiveAsync(() => ExportAsync([selected]));
    }

    /// <summary>Captures every candidate in the scan, including rows hidden by the current search.</summary>
    /// <param name="sender">The complete-scan export command.</param><param name="e">The activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStart) return;
        var rows = _rows.Where(row => row.Asset is not null).ToArray();
        if (rows.Length > 0) await RunExclusiveAsync(() => ExportAsync(rows));
    }

    /// <summary>Runs existing registered writers through Shared while retaining the scan owner until the job drains.</summary>
    /// <param name="rows">The exact candidate occurrences captured by the selected or all command.</param>
    /// <returns>Completion after per-item accounting and the shared job's retirement.</returns>
    private async Task ExportAsync(IReadOnlyList<RecoveryAssetRow> rows)
    {
        var result = _scanResult ?? throw new InvalidOperationException("Recovery has no retained scan.");
        var export = _export ?? throw new InvalidOperationException("Recovery has no bound export presenter.");
        var output = OutputPath.Text.Trim();
        if (output.Length == 0)
        {
            UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.OutputRequired");
            return;
        }
        var destinations = CarveExportDestinations.Plan(result, output);
        var items = rows.Select(row => new RecoveryExportItem(row, destinations[row.Source!])).ToArray();
        UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.Exporting", items.Length);
        var presentation = await export.RunAsync(
            new SequentialOperationRequest<RecoveryExportItem, OperationAttempt<bool>>(items),
            RecoverableExportStatus.Create<RecoveryExportItem, bool>(static written => written,
                static item => item.Row.SourcePath + " / " + item.Row.DisplayName));
        presentation.ThrowIfUnreportedFailure(IsExpectedFailure);
        if (_disposed || _context!.IsClosing) return;
        var completed = presentation.Operation.Results;
        UiText.Bind(LocalStatus, TextBlock.TextProperty,
            presentation.Operation.CancellationRequested ? "Recovery.ExportCancelled" : "Recovery.ExportComplete",
            completed.Count(item => item.Result.IsSuccess && item.Result.Value),
            completed.Count(item => !item.Result.IsSuccess || !item.Result.Value), items.Length);
    }

    /// <summary>Requests scan cancellation without closing an input that the portable scan still owns.</summary>
    /// <param name="sender">The scan cancellation command.</param><param name="e">The activation event.</param>
    private void CancelScan_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed) return;
        try { _scanPreparation.Cancel(); }
        catch (Exception error) { PresentFailure(error); }
    }

    /// <summary>Requests shared job cancellation without clearing confirmed successes or releasing source handles.</summary>
    /// <param name="sender">The export cancellation command.</param><param name="e">The activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed) return;
        try { _export?.Cancel(); }
        catch (Exception error) { PresentFailure(error); }
    }

    /// <summary>Publishes a drain marker before admitting an independent picker, scan or export.</summary>
    /// <param name="action">The captured operation admitted only when this pane is idle.</param>
    /// <returns>The tracked completion; recoverable errors remain visible in this pane.</returns>
    private Task RunExclusiveAsync(Func<Task> action) => CanStart ? _actions.RunAsync(action) : Task.CompletedTask;

    /// <summary>Retains local error text and preserves diagnostic failures for the awaited window shutdown.</summary>
    /// <param name="error">The original operation or cancellation failure.</param>
    private void PresentFailure(Exception error)
    {
        try
        {
            UiText.Bind(LocalStatus, TextBlock.TextProperty, "Recovery.Failed", error.Message);
            if (!IsExpectedFailure(error)) _context?.Window.ReportFailure(nameof(RecoveryTab), error);
        }
        catch (Exception reportingError) { _retirementFailures.Add(new AggregateException(error, reportingError)); }
    }

    /// <summary>Enables commands only when their captured source can remain stable for the next complete job.</summary>
    private void RefreshAvailability()
    {
        InputPanel.IsEnabled = CanStart;
        OutputPanel.IsEnabled = CanStart;
        ExportSelectedButton.IsEnabled = CanStart && _scanResult is not null && _selected?.Asset is not null;
        ExportAllButton.IsEnabled = CanStart && _scanResult is not null && _rows.Any(row => row.Asset is not null);
    }

    /// <summary>Projects a search over retained metadata while keeping the logical selected candidate.</summary>
    private void ApplySearch()
    {
        if (_disposed) return;
        UpdateResultProjection(ApplyResultTableFilter);
    }

    /// <summary>Applies only the metadata query; no source is reopened or rescanned.</summary>
    /// <param name="sender">The retained shared toolbar.</param><param name="e">The search notification.</param>
    private void OnSearchChanged(object? sender, EventArgs e) => ApplySearch();

    /// <summary>Shows structured scan-time metadata for the selected candidate or per-source failure.</summary>
    /// <param name="sender">The retained native result list.</param><param name="e">The selection notification.</param>
    private void ResultList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_disposed || _projecting || FileTableBehavior.GetIsUpdating(ResultTableHost)) return;
        var selectedRow = ResultList.SelectedItem as RecoveryAssetRow;
        if (ReferenceEquals(_selected, selectedRow)) return;
        _selected = selectedRow;
        if (_selected is { } selected) DetailsPane.SetDocument(selected.CreateDetails());
        else DetailsPane.Clear();
        UpdateSelectedPreview();
        RefreshAvailability();
    }

    /// <summary>Updates retained rows while Shared refreshes resource-based details, job text and local status.</summary>
    /// <param name="sender">The existing window display-language owner.</param><param name="e">The language notification.</param>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed || _context is null) return;
        foreach (var row in _rows) row.SetDisplayCatalog(_context.Window.Localization.Language.Catalog);
    }

    /// <summary>Identifies malformed or inaccessible candidates whose failures must not stop later exports.</summary>
    /// <param name="error">The original portable operation exception.</param>
    /// <returns>Whether the error is an expected input or output failure.</returns>
    private static bool IsExpectedFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    /// <summary>Stops admission, drains users and releases sources, with an explicit continuation for audio-only input cleanup.</summary>
    /// <returns>The active first shutdown or continuation, or the retained terminal outcome when no safe continuation applies.</returns>
    /// <remarks>The original shutdown task and cause are never replaced. A later call may retry only Shared's retained
    /// audio input prerequisites after the first attempt settles and all non-audio drains succeeded. Final scan/control
    /// release runs once; permanent prerequisites, scan-close failures and partial control teardown are never replayed.</remarks>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is { } original)
        {
            if (!original.IsCompleted || original.IsCompletedSuccessfully)
            {
                return new ValueTask(original);
            }
            if (_disposeRetryTask is { } active && (!active.IsCompleted || active.IsCompletedSuccessfully))
            {
                return new ValueTask(active);
            }
            if (_disposeContinuationEligible && !_disposeFinalReleaseStarted &&
                _disposePrerequisites is { IsCompletedSuccessfully: true } prerequisites &&
                _previewPermanentRetirement.IsCompletedSuccessfully && _retirementFailures.Count == 0 &&
                _waveRetirement.IsCompleted &&
                (_retiringWaveSession is null ? _waveRetirement.IsCompletedSuccessfully :
                    _waveShutdown is { IsCompleted: true }))
            {
                var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _disposeRetryTask = retry.Task;
                _ = ContinueDisposeAsync(retry, prerequisites);
                return new ValueTask(retry.Task);
            }
            return new ValueTask(_disposeRetryTask ?? original);
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        _thumbnailScan = null;
        Task actionRetirement;
        try { actionRetirement = _actions.DisposeAsync().AsTask(); }
        catch (Exception error) { actionRetirement = Task.FromException(error); }
        _ = DisposeCoreAsync(completion, actionRetirement);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Captures actual non-audio prerequisites separately from the current audio retirement outcome.</summary>
    /// <param name="completion">The first shutdown marker published before callbacks can reenter.</param>
    /// <param name="actionRetirement">The actual action drain, including synchronous admission failure.</param>
    /// <returns>Completion after the first attempt or once-only final release; failures retain their source prerequisites.</returns>
    private async Task DisposeCoreAsync(TaskCompletionSource completion, Task actionRetirement)
    {
        List<Exception> admissionFailures = [];
        Task scanRetirement = Task.CompletedTask;
        Release(() => scanRetirement = _scanPreparation.DisposeAsync().AsTask(), admissionFailures);
        Task exportRetirement = Task.CompletedTask;
        Release(() => exportRetirement = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask, admissionFailures);
        Release(() => _previewActivity?.Dispose(), admissionFailures);
        Release(() => _thumbnailActivity?.Dispose(), admissionFailures);
        Task thumbnailRetirement = Task.CompletedTask;
        Release(() => thumbnailRetirement = RetireRecoveryThumbnailsAsync(), admissionFailures);
        Release(() => ImagePreview.ChannelConversionFailed -= OnPreviewChannelFailed, admissionFailures);
        Task previewRetirement = Task.CompletedTask;
        Release(() => previewRetirement = RetirePreviewAsync(clear: true), admissionFailures);
        Release(() => SearchToolbar.SearchChanged -= OnSearchChanged, admissionFailures);
        Release(() => SearchToolbar.SettingsFailed -= OnRecoveryViewSettingsFailed, admissionFailures);
        Release(() => RecoveryGallery.ThumbnailRequested -= OnRecoveryThumbnailRequested, admissionFailures);
        Release(() => RecoveryGallery.ThumbnailScaleChanged -= OnRecoveryThumbnailScaleChanged, admissionFailures);
        if (_context is { } context)
            Release(() => context.Window.Localization.Language.Changed -= OnLanguageChanged, admissionFailures);
        var admission = admissionFailures.Count == 0 ? Task.CompletedTask :
            Task.FromException(new AggregateException("Recovery shutdown admission failed.", admissionFailures));
        var prerequisites = Task.WhenAll(actionRetirement, scanRetirement, exportRetirement,
            thumbnailRetirement, _thumbnailScaleWork, _viewSettingsInitialization, admission);
        _disposePrerequisites = prerequisites;
        var drain = Task.WhenAll(prerequisites, previewRetirement);
        List<Exception> failures = [];
        try { await drain; }
        catch (Exception error)
        {
            if (drain.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
            else failures.Add(error);
        }
        failures.AddRange(_retirementFailures);
        if (failures.Count > 0 || !prerequisites.IsCompletedSuccessfully ||
            !_previewPermanentRetirement.IsCompletedSuccessfully || !_waveRetirement.IsCompletedSuccessfully ||
            _retiringWaveSession is not null)
        {
            // Eligibility is proven by independent drain states, never by interpreting an aggregate's exception types.
            _disposeContinuationEligible = prerequisites.IsCompletedSuccessfully &&
                _previewPermanentRetirement.IsCompletedSuccessfully && _retirementFailures.Count == 0;
            if (failures.Count == 0)
            {
                failures.Add(new InvalidOperationException("Recovery preview inputs remain retained."));
            }
            completion.TrySetException(new AggregateException("Recovery workflow prerequisites could not retire.", failures));
            return;
        }
        await CompleteDisposeReleaseAsync(completion);
    }

    /// <summary>Retries only retained audio cleanup after a settled shutdown with successful non-audio prerequisites.</summary>
    /// <param name="completion">The continuation marker published before invoking any native or cleanup callback.</param>
    /// <param name="prerequisites">The exact successful non-audio drain retained from the original shutdown.</param>
    /// <returns>Completion after a failed retry or the single deferred release; original shutdown failure remains unchanged.</returns>
    private async Task ContinueDisposeAsync(TaskCompletionSource completion, Task prerequisites)
    {
        Task? drain = null;
        try
        {
            var waveRetirement = RetireWavePreviewAsync();
            _previewRetirement = Task.WhenAll(_previewPermanentRetirement, waveRetirement);
            drain = Task.WhenAll(prerequisites, _previewRetirement);
            await drain;
            if (_retirementFailures.Count > 0)
            {
                throw new AggregateException("Recovery retained a permanent reporting failure.", _retirementFailures);
            }
            if (_retiringWaveSession is not null)
            {
                throw new InvalidOperationException("Recovery audio inputs remain retained.");
            }
        }
        catch (Exception error)
        {
            if (drain is null || !prerequisites.IsCompletedSuccessfully ||
                !_previewPermanentRetirement.IsCompletedSuccessfully || _retirementFailures.Count > 0)
            {
                _disposeContinuationEligible = false;
            }
            var failures = drain?.Exception?.InnerExceptions;
            completion.TrySetException(failures is { Count: > 0 }
                ? new AggregateException("Recovery audio cleanup continuation failed.", failures)
                : error);
            return;
        }
        await CompleteDisposeReleaseAsync(completion);
    }

    /// <summary>Releases the original scan and native controls once after every actual prerequisite succeeded.</summary>
    /// <param name="completion">The active first-shutdown or continuation marker, completed only after this phase settles.</param>
    /// <returns>Completion after all final releases are attempted; failed scan/control release remains permanent.</returns>
    private async Task CompleteDisposeReleaseAsync(TaskCompletionSource completion)
    {
        _disposeContinuationEligible = false;
        _disposeFinalReleaseStarted = true;
        List<Exception> failures = [];
        if (_scanResult is { } scan)
        {
            try
            {
                await scan.DisposeAsync();
                _scanResult = null;
            }
            catch (Exception error)
            {
                failures.Add(error);
                failures.AddRange(_retirementFailures);
                completion.TrySetException(new AggregateException("Recovery scan cleanup failed.", failures));
                return;
            }
        }
        try { await SearchToolbar.DisposeAsync(); }
        catch (Exception error) { failures.Add(error); }
        Release(RetireResultTable, failures);
        Release(RecoveryGallery.Dispose, failures);
        Release(AudioPreview.Dispose, failures);
        Release(DetailsPane.Dispose, failures);
        Release(Workspace.Dispose, failures);
        _rows = [];
        _selected = null;
        failures.AddRange(_retirementFailures);
        if (failures.Count == 0)
        {
            completion.TrySetResult();
        }
        else
        {
            completion.TrySetException(new AggregateException("Recovery workflow cleanup failed.", failures));
        }
    }

    /// <summary>Attempts one independent release while retaining its original error for complete retirement.</summary>
    /// <param name="action">The synchronous cleanup or asynchronous-retirement admission.</param>
    /// <param name="failures">The owning retirement operation's accumulated failures.</param>
    private static void Release(Action action, List<Exception> failures)
    {
        try { action(); }
        catch (Exception error) { failures.Add(error); }
    }

    /// <summary>Captures an occurrence and portable destination plan without copying bytes or reopening paths.</summary>
    /// <param name="Row">The original candidate and retained source handle.</param>
    /// <param name="OutputDirectory">The source's collision-safe destination selected before processing.</param>
    private sealed record RecoveryExportItem(RecoveryAssetRow Row, string OutputDirectory);

    /// <summary>Routes the native pane's occurrence adapter through the registered portable carved writer.</summary>
    private sealed class RecoveryExportOperation : IExecutableOperation<RecoveryExportItem, bool>
    {
        /// <summary>Borrows the exact scanned handle until the existing registered writer completes.</summary>
        /// <param name="request">The captured candidate and independent output directory.</param>
        /// <param name="cancellationToken">The shared export job's explicit cancellation.</param>
        /// <returns>The registered operation's unchanged successful-write result.</returns>
        public Task<bool> ExecuteAsync(RecoveryExportItem request, CancellationToken cancellationToken = default) =>
            AweOperations.ExportCarvedAsync(new CarvedAssetExportRequest(request.Row.Source!.SourceHandle,
                request.Row.Asset!, request.OutputDirectory), cancellationToken);
    }
}
