// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>Converts checked original model occurrences through the existing source and shared export owners.</summary>
public sealed partial class ArchiveTab
{
    private readonly Button _modelExportOptionsButton = new();
    private readonly Button _convertCheckedModels = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Flyout _modelExportFlyout = new();
    private readonly ModelConversionOptionsControl _modelExportOptions = new();
    private readonly NumberBox _modelExportUnits = new() { MinWidth = 0 };
    private readonly TextBox _modelExportReport = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        MaxHeight = 200, Visibility = Visibility.Collapsed
    };
    private ExportJobPresenter<ModelExportJobRequest, bool>? _modelExportJobs;
    private IAsyncDisposable? _failedArchiveModelInputOwner;
    private long _modelExportRevision;
    private bool _modelExportPresentationActive;
    private Func<bool>? _modelExportFailureCanPublish;

    /// <summary>Adds one compact native command with retained contextual options and an optional selectable result report.</summary>
    /// <param name="actions">The existing checked-export action row.</param>
    private void InitializeModelExportControls(Panel actions)
    {
        UiText.Bind(_modelExportOptionsButton, ContentControl.ContentProperty, "Archive.Models.ConvertChecked");
        UiText.Bind(_modelExportOptionsButton, AutomationProperties.NameProperty, "Archive.Models.ConvertChecked");
        AutomationProperties.SetAutomationId(_modelExportOptionsButton, "Archive.Models.Options");
        AutomationProperties.SetAutomationId(_modelExportUnits, "Archive.Models.Units");
        AutomationProperties.SetAutomationId(_modelExportReport, "Archive.Models.Report");
        UiText.Bind(_modelExportUnits, NumberBox.HeaderProperty, "Models.SourceConversion.Units");
        UiText.Bind(_modelExportUnits, AutomationProperties.NameProperty, "Models.SourceConversion.Units");
        UiText.Bind(_modelExportUnits, AutomationProperties.HelpTextProperty, "Models.SourceConversion.UnitsHelp");
        UiText.Bind(_modelExportUnits, ToolTipService.ToolTipProperty, "Models.SourceConversion.UnitsHelp");
        UiText.Bind(_modelExportReport, TextBox.HeaderProperty, "Archive.Models.Report");
        UiText.Bind(_modelExportReport, AutomationProperties.NameProperty, "Archive.Models.Report");
        _modelExportOptions.WorkflowOptions = _modelExportUnits;
        ConfigureButton(_convertCheckedModels, "Archive.Models.Convert", "Archive.Models.Convert", ConvertCheckedModels_Click);
        var help = new TextBlock { TextWrapping = TextWrapping.Wrap };
        UiText.Bind(help, TextBlock.TextProperty, "Archive.Models.Help");
        var options = new StackPanel { Spacing = 8, MinWidth = 240, MaxWidth = 360 };
        options.Children.Add(help);
        options.Children.Add(_modelExportOptions);
        options.Children.Add(_convertCheckedModels);
        options.Children.Add(_modelExportReport);
        _modelExportFlyout.Content = new ScrollViewer
        {
            Content = options, MaxHeight = 560,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _modelExportOptionsButton.Flyout = _modelExportFlyout;
        _modelExportOptionsButton.IsEnabled = _convertCheckedModels.IsEnabled = false;
        actions.Children.Add(_modelExportOptionsButton);
    }

    /// <summary>Binds unopened options to the window's existing live language and registered model writers.</summary>
    /// <param name="localization">The borrowed window language controller.</param>
    private void BindModelExport(LocalizationController localization)
    {
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(_modelExportFlyout.Content, localization);
        _modelExportOptions.Initialize(ModelWorkflow.CreateWriters(), localization, "Archive.Models");
        _modelExportJobs = new ExportJobPresenter<ModelExportJobRequest, bool>(new ModelExportJobOperation(),
            _exportProgress, _exportStatus, _cancelExport, localization, static written => written);
    }

    /// <summary>Enables checked conversion independently of preview focus and keeps completed reports available in the flyout.</summary>
    private void RefreshModelExportControls()
    {
        var busy = _exportActions.IsBusy || _modelExportJobs?.IsRunning == true;
        var selected = CurrentSelectionSnapshot() is not null && _selection is { SelectedCount: > 0 };
        _modelExportOptionsButton.IsEnabled = !_disposed && (selected || _modelExportReport.Text.Length > 0);
        _convertCheckedModels.IsEnabled = !_disposed && selected && !busy;
        _modelExportOptions.IsEnabled = !busy;
    }

    /// <summary>Invalidates only model-export presentation when another export borrows the common status controls.</summary>
    private void ClearModelExportPresentation()
    {
        ++_modelExportRevision;
        _modelExportPresentationActive = false;
        _modelExportJobs?.ClearPresentation();
    }

    /// <summary>Rejects old-source reports while allowing an admitted conversion to keep its original source and cancellation owner.</summary>
    private void ResetModelExportSource()
    {
        ++_modelExportRevision;
        _modelExportReport.Text = string.Empty;
        _modelExportReport.Visibility = Visibility.Collapsed;
        if (_modelExportPresentationActive) _modelExportJobs?.ClearPresentation();
        _modelExportPresentationActive = false;
    }

    /// <summary>Admits checked conversion through the same serialized command owner as extraction and image export.</summary>
    /// <param name="sender">The contextual conversion command.</param><param name="args">Its native activation.</param>
    private async void ConvertCheckedModels_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || _exportActions.IsBusy) return;
        await _exportActions.RunAsync(ConvertCheckedModelsAsync);
    }

    /// <summary>Keeps preparation or writer errors observable even if unadmitted source retirement also fails.</summary>
    /// <returns>Completion after the picker, job and original source ownership settle.</returns>
    private async Task ConvertCheckedModelsAsync()
    {
        await RetryFailedArchiveModelInputOwnerAsync();
        Exception? failure = null;
        try { await ConvertCheckedModelsCoreAsync(error => failure = error); }
        catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Captures checks and options before preparing source projections off the UI thread and choosing an output folder.</summary>
    /// <param name="retainFailure">Retains processing failures independently from subsequent input retirement.</param>
    /// <returns>Completion after captured per-item results and any failed reader owners reach the existing presenter.</returns>
    private async Task ConvertCheckedModelsCoreAsync(Action<Exception> retainFailure)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context ||
            _modelExportJobs is not { IsRunning: false } export ||
            CurrentSelectionSnapshot() is not { } snapshot || _source is not { } catalog ||
            _selection is not { SelectedCount: > 0 } selection) return;
        var options = _modelExportOptions.CaptureOptions();
        var units = _modelExportUnits.Value;
        if (!double.IsFinite(units) || units <= 0)
        {
            UiText.Bind(_exportStatus, TextBlock.TextProperty, "Models.SourceConversion.InvalidUnits");
            _modelExportUnits.Focus(FocusState.Programmatic);
            return;
        }
        var entries = selection.CaptureSelected(snapshot);
        BrowserLease? lease = snapshot.AcquireLease();
        ModelExportInputOwner? inputOwner = null;
        var revision = ++_modelExportRevision;
        _modelExportFailureCanPublish = () => CanPublishModelExport(revision, snapshot, catalog);
        using var cancellation = new CancellationTokenSource();
        using var preparation = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, cancellation.Token);
        _exportCancellation = cancellation;
        try
        {
            _exportJobs?.ClearPresentation();
            _imageExportJobs?.ClearPresentation();
            export.ClearPresentation();
            _modelExportPresentationActive = true;
            _modelExportReport.Text = string.Empty;
            _modelExportReport.Visibility = Visibility.Collapsed;
            _modelExportFlyout.Hide();
            RefreshExportControls();
            UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.Models.Preparing");
            var source = await Task.Run(async () => await ModelArchiveSource.OpenAsync(catalog, entries,
                readerOptions: null, preparation.Token).ConfigureAwait(false), preparation.Token);
            inputOwner = new ModelExportInputOwner(source, lease);
            lease = null;
            preparation.Token.ThrowIfCancellationRequested();
            if (!CanPublishModelExport(revision, snapshot, catalog)) return;
            if (source.Inputs.Count == 0)
            {
                UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.Models.None");
                return;
            }
            var output = await _exportDestination.CaptureAsync(() => context.Window.PickFolderAsync(),
                () => CanPublishModelExport(revision, snapshot, catalog));
            preparation.Token.ThrowIfCancellationRequested();
            if (!CanPublishModelExport(revision, snapshot, catalog)) return;
            if (output is null)
            {
                UiText.Bind(_exportStatus, TextBlock.TextProperty, "Models.SourceConversion.Canceled");
                return;
            }
            var request = ModelWorkflow.CreateConversionRequest(source.Inputs, output, options, units,
                cancellationToken: CancellationToken.None);
            ModelConvertResult? completed = null;
            var item = new ModelExportJobRequest(request, result => completed = result, inputOwner);
            var captions = new ExportStatusText<ModelExportJobRequest, bool>(
                _ => DocumentText.Resource("Models.SourceConversion.Preparing"),
                _ => DocumentText.Resource("Models.SourceConversion.Preparing"),
                (job, _) => ArchiveModelExportCaption(completed, job.CancellationRequested));
            Task<ExportPresentationResult<ModelExportJobRequest, bool>> execution = export.RunAsync(
                new SequentialOperationRequest<ModelExportJobRequest, bool>([item]), captions,
                inputOwner, cancellationToken: CancellationToken.None);
            inputOwner = null;
            try
            {
                var presentation = await execution;
                if (presentation.Operation.FailedInputOwner is { } failedOwner) _failedArchiveModelInputOwner = failedOwner;
                presentation.ThrowIfUnreportedFailure();
            }
            finally
            {
                if (completed is not null && CanPublishModelExport(revision, snapshot, catalog))
                {
                    using var report = new StringWriter(CultureInfo.InvariantCulture);
                    ModelConvertTextFormatter.Write(report, completed, CancellationToken.None);
                    _modelExportReport.Text = report.ToString();
                    _modelExportReport.Visibility = Visibility.Visible;
                }
            }
        }
        catch (OperationCanceledException) when (preparation.IsCancellationRequested)
        {
            if (CanPublishModelExport(revision, snapshot, catalog))
                UiText.Bind(_exportStatus, TextBlock.TextProperty, "Models.SourceConversion.Canceled");
        }
        catch (Exception error) { retainFailure(error); }
        finally
        {
            if (ReferenceEquals(_exportCancellation, cancellation)) _exportCancellation = null;
            if (inputOwner is not null) await RetireArchiveModelInputOwnerAsync(inputOwner);
            else if (lease is not null) await RetireArchiveModelInputOwnerAsync(new ModelExportInputOwner(lease));
        }
    }

    /// <summary>Allows only the original source and command revision to update conversion details.</summary>
    /// <param name="revision">The admission revision captured before source preparation.</param>
    /// <param name="snapshot">The original window-owned source generation.</param>
    /// <param name="catalog">The original metadata projection, independent of later selection changes.</param>
    /// <returns>Whether the retained pane still displays this exact source and command.</returns>
    private bool CanPublishModelExport(long revision, BrowserSnapshot snapshot, AssetBrowserCatalog catalog) =>
        !_disposed && _workflowContext is { IsClosing: false } && revision == _modelExportRevision &&
        !snapshot.CancellationToken.IsCancellationRequested && ReferenceEquals(snapshot, CurrentSelectionSnapshot()) &&
        ReferenceEquals(catalog, _source);

    /// <summary>Uses existing common conversion captions for real successes, skips, failures and cancellation.</summary>
    /// <param name="result">The original per-item terminal result, or null before a result was produced.</param>
    /// <param name="canceled">Whether the shared job received explicit cancellation.</param>
    /// <returns>A live-localized common caption without changing machine outcomes.</returns>
    private static DocumentText ArchiveModelExportCaption(ModelConvertResult? result, bool canceled)
    {
        if (result is null) return DocumentText.Resource(canceled
            ? "Models.SourceConversion.Canceled" : "Models.SourceConversion.Failed");
        return DocumentText.Resource(result.Canceled ? "Models.SourceConversion.CanceledCounts" : "Models.SourceConversion.Completed",
            result.Items.Count(item => item.Outcome == ModelItemOutcome.Converted),
            result.Items.Count(item => item.Outcome == ModelItemOutcome.Skipped),
            result.Items.Count(item => item.Outcome is not (ModelItemOutcome.Converted or ModelItemOutcome.Skipped or ModelItemOutcome.Canceled)),
            result.ExitCode);
    }

    /// <summary>Attempts cleanup once and retains a failed source owner for the next explicit command or shutdown retry.</summary>
    /// <param name="owner">The original projection and lease, including any returned readers.</param>
    /// <returns>Completion after cleanup succeeds; failure leaves the owner in the pane's single retry slot.</returns>
    private async Task RetireArchiveModelInputOwnerAsync(ModelExportInputOwner owner)
    {
        try { await owner.DisposeAsync(); }
        catch { _failedArchiveModelInputOwner = owner; throw; }
    }

    /// <summary>Retries the single failed owner after all its readers have stopped, without releasing the slot early.</summary>
    /// <returns>Completion after one explicit retry; a failure keeps the owner available for a later call.</returns>
    private async Task RetryFailedArchiveModelInputOwnerAsync()
    {
        if (_failedArchiveModelInputOwner is not { } owner) return;
        await owner.DisposeAsync();
        _failedArchiveModelInputOwner = null;
    }

    /// <summary>Retries retained export input after failed shutdown while preserving its original failure and other cleanup paths.</summary>
    /// <param name="previous">The completed failed shutdown operation.</param>
    /// <returns>A failed task preserving the original diagnostic after retained input recovery is attempted.</returns>
    private async Task RetryModelExportRetirementAsync(Task previous)
    {
        try { await RetryFailedArchiveModelInputOwnerAsync(); }
        catch (Exception failure)
        {
            throw new AggregateException("Archive model input retirement remains incomplete after shutdown.", previous.Exception!, failure);
        }
        await RetryContentRetirementAsync(previous);
    }
}
