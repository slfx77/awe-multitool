using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Exports only a uniquely bound dialogue voice while retaining the exact admitted source independently of playback.</summary>
public sealed partial class ScriptsTab
{
    private ExportJobPresenter<DialogueAudioRequest, DialogueAudioResult>? _voiceExport;
    private DialogueAudioCandidate? _dialogueExportCandidate;
    private BrowserSnapshot? _dialogueExportSnapshot;
    private bool _dialogueExportRowVisible;
    private readonly ExclusiveWorkflowOperation _voiceExportActions;

    /// <summary>Captures the current unique binding before any native picker can change the selected row.</summary>
    /// <param name="sender">The matched-row export command.</param><param name="e">The native activation event.</param>
    private async void ExportDialogue_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _voiceExportActions.IsBusy || _dialogueExportCandidate is not { } candidate ||
            _dialogueExportSnapshot is not { } snapshot) return;
        await RunScriptExportAsync(_voiceExportActions, revision => ExportDialogueAsync(candidate, snapshot, revision));
    }

    /// <summary>Writes the captured voice through the registered verified-byte operation, refusing existing output.</summary>
    /// <param name="candidate">The exact identity, length and digest accepted by the selected row's resolver.</param>
    /// <param name="snapshot">The source generation that owns the binding and original voice.</param>
    /// <param name="revision">The source revision captured before shared admission updates native controls.</param>
    /// <returns>Completion after picker, shared publication, result disposal and source-lease retirement.</returns>
    private async Task ExportDialogueAsync(DialogueAudioCandidate candidate, BrowserSnapshot snapshot, long revision)
    {
        if (!Workflow.Window.SupportsSaveFilePicker) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || !CanExportScriptSource(snapshot, revision)) return;
            status = WindowWorkflowContext.CaptureStatus(status, () => CanExportScriptSource(snapshot, revision));
            using var work = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, _scriptsLifetime.Token);
            var name = Path.GetFileNameWithoutExtension(candidate.Audio.Name) + ".wav";
            var description = Workflow.Window.Localization.Language.Catalog.GetString("Scripts.Dialogue.WaveFormat");
            var destination = await Workflow.Window.PickSaveFileAsync(name, description, [".wav"], work.Token);
            if (destination is null || !CanExportScriptSource(snapshot, revision)) return;
            var export = _voiceExport ?? throw new InvalidOperationException("The dialogue export presenter is not bound to a window.");
            var request = new DialogueAudioRequest(candidate, destination);
            var presentation = await export.RunAsync(
                new SequentialOperationRequest<DialogueAudioRequest, DialogueAudioResult>([request]), cancellationToken: work.Token);
            try
            {
                presentation.ThrowIfUnreportedFailure();
                if (CanExportScriptSource(snapshot, revision) && presentation.Operation.Results.Count != 0)
                {
                    var path = presentation.Operation.Results[^1].Result.FilePath;
                    UiText.Bind(DialogueExportStatus, TextBlock.TextProperty, "Scripts.Dialogue.Written", path);
                    status.SetStatusResource("Scripts.Dialogue.Written", path);
                }
            }
            finally
            {
                foreach (var completed in presentation.Operation.Results) await completed.Result.DisposeAsync();
            }
        }
        catch (OperationCanceledException) { /* Replacement and shutdown retire only this job, leaving published output intact. */ }
        catch (Exception error) when (!_disposed) { ReportScriptExportFailure(error, status, revision, DialogueExportStatus); }
    }

    /// <summary>Clears row admission while leaving an already captured export independent of selection or playback changes.</summary>
    private void ResetDialogueExportSelection()
    {
        _dialogueExportCandidate = null;
        _dialogueExportSnapshot = null;
        _dialogueExportRowVisible = false;
        if (!_voiceExportActions.IsBusy) _voiceExport?.ClearPresentation();
        RefreshDialogueExportAvailability();
    }

    /// <summary>Enables export only after a unique binding is available; unresolved, missing and ambiguous rows cannot start it.</summary>
    private void RefreshDialogueExportAvailability()
    {
        if (!_constructed || _disposed || _workflowContext is null) return;
        DialogueExportPanel.Visibility = _dialogueExportRowVisible || _voiceExportActions.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        ExportDialogueButton.IsEnabled = !_voiceExportActions.IsBusy && _dialogueExportCandidate is not null &&
            Workflow.Window.SupportsSaveFilePicker && _dialogueExportSnapshot is { } snapshot &&
            CanExportScriptSource(snapshot, _scriptExportRevision);
    }

    /// <summary>Cancels only the admitted voice export, independently of paused or active dialogue playback.</summary>
    /// <param name="sender">The voice-job cancellation command.</param><param name="e">The activation event.</param>
    private void CancelDialogueExport_Click(object sender, RoutedEventArgs e) => _voiceExport?.Cancel();
}
