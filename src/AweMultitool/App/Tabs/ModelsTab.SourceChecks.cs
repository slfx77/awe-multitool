using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;

namespace AweMultitool;

/// <summary>Runs original-source inspection, validation and writer assessment independently of preview preparation and export jobs.</summary>
public sealed partial class ModelsTab
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "This field borrows the using-scoped cancellation source in RunSourceCheckCoreAsync; its finally block clears the field before the local owner is disposed.")]
    private CancellationTokenSource? _sourceCheckCancellation;
    private long _sourceCheckRevision;

    /// <summary>Initializes one native result surface and lists the actual registered writer identifiers.</summary>
    private void InitializeSourceChecks()
    {
        SourceCheckResultView.Initialize(Workflow.Window.Localization, "Models.SourceChecks.Result");
        SourceCheckResultView.Failed += SourceCheckPresentationFailed;
        foreach (var format in ModelWorkflow.CreateWriters().Writers.Select(writer => writer.Format))
            SourceCheckWriter.Items.Add(new ComboBoxItem { Content = format.ToUpperInvariant(), Tag = format });
        if (SourceCheckWriter.Items.Count > 0) SourceCheckWriter.SelectedIndex = 0;
        RefreshSourceCheckControls();
    }

    /// <summary>Reports a native metadata-page failure without replacing the current preview or invoking another read.</summary>
    /// <param name="sender">The retained Shared result view.</param><param name="error">The presentation failure.</param>
    private void SourceCheckPresentationFailed(object? sender, Exception error)
    {
        if (!_disposed) Report(error, CaptureSelectionStatus());
    }

    /// <summary>Updates context-only options without changing the current result, export settings or selected model.</summary>
    /// <param name="sender">The assessment selector.</param><param name="args">The native selection notification.</param>
    private void SourceCheckMode_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_constructed && !_disposed) RefreshSourceCheckControls();
    }

    /// <summary>Admits checks from the original model identity even when renderer or prepared-preview conversion failed.</summary>
    private void RefreshSourceCheckControls()
    {
        if (!_constructed || _disposed) return;
        var mode = (SourceCheckMode.SelectedItem as ComboBoxItem)?.Tag as string;
        var fidelity = mode == "fidelity";
        var busy = _sourceCheckActions.IsBusy;
        SourceCheckWriterOptions.Visibility = fidelity ? Visibility.Visible : Visibility.Collapsed;
        SourceCheckMode.IsEnabled = !busy;
        SourceCheckUnits.IsEnabled = !busy;
        SourceCheckWriter.IsEnabled = !busy;
        SourceCheckScale.IsEnabled = !busy;
        RunSourceCheckButton.IsEnabled = !busy && _workflowContext is { IsClosing: false } &&
            SupportsSourceConversion(SelectedRow as ModelEntry);
        CancelSourceCheckButton.IsEnabled = busy &&
            _sourceCheckCancellation is { IsCancellationRequested: false };
        SourceCheckProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!_disposed) UiText.Bind(SourceCheckHelp, TextBlock.TextProperty, mode switch
        {
            "validate" => "Models.SourceChecks.ValidateHelp",
            "fidelity" => "Models.SourceChecks.FidelityHelp",
            _ => "Models.SourceChecks.InspectHelp"
        });
    }

    /// <summary>Cancels and invalidates the previous selection's read-only assessment without releasing its retained inputs early.</summary>
    private void RetireSourceChecks()
    {
        ++_sourceCheckRevision;
        _sourceCheckCancellation?.Cancel();
        SourceCheckResultView.Clear();
        if (!_disposed) UiText.Bind(SourceCheckStatus, TextBlock.TextProperty, "Models.SourceChecks.Ready");
        RefreshSourceCheckControls();
    }

    /// <summary>Admits one complete assessment and source cleanup independently of exports and native previews.</summary>
    /// <param name="sender">The run action.</param><param name="args">The native activation event.</param>
    private async void RunSourceCheck_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || Workflow.IsClosing || _sourceCheckActions.IsBusy) return;
        var status = CaptureSelectionStatus();
        await _sourceCheckActions.RunAsync(async () =>
        {
            // Capture the selected source and options before presentation can raise selection events.
            try { await RunSourceCheckAsync(); }
            catch (Exception error) when (!_disposed) { Report(error, status); }
        });
    }

    /// <summary>Requests cancellation while leaving input ownership with the tracked operation until cleanup completes.</summary>
    /// <param name="sender">The cancel action.</param><param name="args">The native activation event.</param>
    private void CancelSourceCheck_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed) return;
        _sourceCheckCancellation?.Cancel();
        RefreshSourceCheckControls();
    }

    /// <summary>Retains processing and presentation failures until all source cleanup has completed.</summary>
    /// <returns>Completion after inspection, presentation metadata preparation and all input/cache/source retirement.</returns>
    private async Task RunSourceCheckAsync()
    {
        Exception? failure = null;
        try { await RunSourceCheckCoreAsync(error => failure = error); }
        catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Captures original source interpretation once, executes Shared and publishes only the current selection's metadata.</summary>
    /// <param name="retainFailure">Retains a processing or presentation failure before source cleanup can also fail.</param>
    /// <returns>Completion after the selected input owners retire, including their cleanup errors.</returns>
    private async Task RunSourceCheckCoreAsync(Action<Exception> retainFailure)
    {
        if (SelectedRow is not ModelEntry selected || !SupportsSourceConversion(selected)) return;
        var mode = (SourceCheckMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "inspect";
        var path = SelectedModelPath(selected);
        var ordinal = selected.OmtDirectoryOrdinal;
        var animationChoice = (AnimationCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var ownAnimation = selected.Source is ModelSource.Granny1 or ModelSource.Granny2 &&
                           animationChoice == "Models.Animation.Own";
        var animation = selected.Source is ModelSource.Granny1 or ModelSource.Granny2 &&
            animationChoice == "Models.Animation.Clip" ? selected.ExplicitAnimationPath : null;
        var outfit = selected.Source == ModelSource.Granny2 && _outfitSelections.TryGetValue(selected, out var chosenOutfit)
            ? chosenOutfit : null;
        double? units = double.IsNaN(SourceCheckUnits.Value) ? null : SourceCheckUnits.Value;
        if (units is { } value && (!double.IsFinite(value) || value <= 0) || mode == "fidelity" && units is null)
        {
            UiText.Bind(SourceCheckStatus, TextBlock.TextProperty, "Models.SourceChecks.InvalidUnits");
            SourceCheckUnits.Focus(FocusState.Programmatic);
            return;
        }
        ModelConvertOptions? writerOptions = null;
        if (mode == "fidelity")
        {
            if (!double.IsFinite(SourceCheckScale.Value) || SourceCheckScale.Value <= 0 ||
                SourceCheckWriter.SelectedItem is not ComboBoxItem { Tag: string format })
            {
                UiText.Bind(SourceCheckStatus, TextBlock.TextProperty, "Models.SourceChecks.InvalidWriterOptions");
                return;
            }
            writerOptions = new ModelConvertOptions(format, SourceCheckScale.Value);
        }

        var root = Workflow.Workspace.Folder;
        var lease = _modelRoot is not null ? _folder?.AcquireCurrent() : null;
        if (_modelRoot is not null && lease is null) return;
        var independent = lease is null ? new FolderAssetSource(Path.GetDirectoryName(path)!) : null;
#pragma warning disable CA2000 // _auxiliarySourceCleanup owns this input; the finally block awaits its retirement lease and retains failed cleanup for retry.
        var inputOwner = new ModelExportInputOwner((IAsyncDisposable?)lease ?? independent!);
#pragma warning restore CA2000
        var sourceRetirement = _auxiliarySourceCleanup.Own(inputOwner)!;
        var revision = _sourceCheckRevision;
        Exception? failure = null;
        OperationCanceledException? canceledPresentationFailure = null;
        try
        {
            if (_modelRoot is not null && (lease is null || root is null || lease.Snapshot.CancellationToken != _modelSourceCancellation)) return;
            var source = lease?.Snapshot.Source ?? independent!;
            var physicalRoot = lease is null ? Path.GetDirectoryName(path)! : root!;
            var input = ModelWorkflow.CreateFileInput(source, physicalRoot, path);
            IReadOnlyDictionary<string, string>? readerOptions = selected.Source is ModelSource.Granny1 or ModelSource.Granny2
                ? CaptureModelReaderOptions(physicalRoot, ownAnimation, animation, outfit) : null;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                lease?.Snapshot.CancellationToken ?? CancellationToken.None);
            _sourceCheckCancellation = cancellation;
            revision = ++_sourceCheckRevision;
            ModelInfoResult? result = null;
            ModelInfoPresentation? presentation = null;
            try
            {
                SourceCheckResultView.Clear();
                RefreshSourceCheckControls();
                UiText.Bind(SourceCheckStatus, TextBlock.TextProperty, "Models.SourceChecks.Running", Path.GetFileName(path));
                var token = cancellation.Token;
                var request = mode switch
                {
                    "validate" => ModelWorkflow.CreateValidationRequest(input, units, ordinal, readerOptions, token),
                    "fidelity" => ModelWorkflow.CreateFidelityRequest(input, writerOptions!, units, ordinal, readerOptions, token),
                    _ => ModelWorkflow.CreateInspectionRequest(input, units, ordinal, readerOptions, token)
                };
                var domain = new InspectionDomain(source, lease?.Snapshot.Generation ?? 0, selected,
                    typeof(ModelInfoResult), typeof(ModelEntry), 0);
                await Task.Run(async () =>
                {
                    result = await ModelWorkflow.InfoAsync(request, token).ConfigureAwait(false);
                    inputOwner.Capture(result);
                    presentation = new ModelInfoPresentation(result, domain, token);
                }, token);
            }
            catch (OperationCanceledException error) when (cancellation.IsCancellationRequested)
            {
                // Cancellation status is published below after the assessment stops using its inputs.
                if (result is not null) canceledPresentationFailure = error;
            }
            catch (Exception error) { failure = error; }
            finally
            {
                if (ReferenceEquals(_sourceCheckCancellation, cancellation))
                {
                    _sourceCheckCancellation = null;
                }
                try
                {
                    var current = !_disposed && revision == _sourceCheckRevision && ReferenceEquals(SelectedRow, selected) &&
                        (lease is null || _folder?.IsCurrent(lease.Snapshot) == true);
                    if (current)
                    {
                        if (!cancellation.IsCancellationRequested && presentation is not null)
                        {
                            try
                            {
                                SourceCheckResultView.SetPresentation(presentation,
                                    lease?.Snapshot.CancellationToken ?? CancellationToken.None);
                            }
                            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                            {
                                // Source revocation is expected; obsolete metadata must not be published.
                            }
                            catch (Exception error)
                            {
                                failure = failure is null ? error : new AggregateException(failure, error);
                            }
                        }
                        var statusKey = "Models.SourceChecks.Completed";
                        if (failure is not null) statusKey = "Models.SourceChecks.Failed";
                        else if (cancellation.IsCancellationRequested || result?.Status == ModelInfoStatus.Canceled)
                            statusKey = "Models.SourceChecks.Canceled";
                        else if (result?.ExitCode != 0) statusKey = "Models.SourceChecks.CompletedWithIssues";
                        UiText.Bind(SourceCheckStatus, TextBlock.TextProperty, statusKey);
                    }
                    RefreshSourceCheckControls();
                }
                catch (Exception error) { failure = failure is null ? error : new AggregateException(failure, error); }
                if (failure is not null) retainFailure(failure);
            }
        }
        catch (Exception error)
        {
            failure = failure is null ? error : new AggregateException(failure, error);
            retainFailure(failure);
        }
        finally
        {
            // The same group retains a failed reader, cache and original source for an explicit cleanup retry.
            // Keep the source alive until the current-selection publication above has finished.
            try { await sourceRetirement.DisposeAsync(); }
            catch (Exception cleanupFailure)
            {
                if (canceledPresentationFailure is not null)
                {
                    failure = failure is null ? canceledPresentationFailure : new AggregateException(canceledPresentationFailure, failure);
                }
                try
                {
                    var current = !_disposed && revision == _sourceCheckRevision && ReferenceEquals(SelectedRow, selected) &&
                        (lease is null || _folder?.IsCurrent(lease.Snapshot) == true);
                    if (current) UiText.Bind(SourceCheckStatus, TextBlock.TextProperty, "Models.SourceChecks.Failed");
                }
                catch (Exception presentationFailure)
                {
                    cleanupFailure = new AggregateException(cleanupFailure, presentationFailure);
                }
                failure = failure is null ? cleanupFailure : new AggregateException(failure, cleanupFailure);
                retainFailure(failure);
            }
        }
    }
}
