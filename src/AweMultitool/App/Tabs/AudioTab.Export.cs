using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using Microsoft.UI.Xaml;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>
///     The export pane. Sounds are written through <see cref="OmtAssetWriter" />, so container and loose
///     output trees match what the <c>audio</c> verb produces.
/// </summary>
public sealed partial class AudioTab
{
    /// <summary>Updates the retained destination through the shared picker owner while this pane remains usable.</summary>
    /// <param name="sender">The shared destination's native browse command.</param>
    /// <param name="e">The native activation event.</param>
    private async void BrowseExportDestination_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context) return;
        await _destinationActions.RunAsync(async () =>
        {
            await ExportDestination.PickAsync(context.Window.PickFolderAsync,
                () => !_disposed && !context.IsClosing);
        });
    }

    /// <summary>Enables selection-dependent sound export actions together.</summary>
    /// <param name="enabled">Whether the current sound can be exported.</param>
    private void SetExportEnabled(bool enabled)
    {
        ExportSelectedButton.IsEnabled = enabled && !_disposed && !_exportActions.IsBusy;
        ExportContainerButton.IsEnabled = enabled && !_disposed && !_exportActions.IsBusy;
    }

    /// <summary>Refreshes every export command from current selection/checks without changing playback or gallery focus.</summary>
    private void RefreshAudioExportAvailability()
    {
        if (!_constructed || _disposed || _workflowContext is not { IsClosing: false } context) return;
        var current = context.Workspace.Session.Current is { } snapshot &&
            CanAdmitAudioExport(snapshot, Volatile.Read(ref _rootGeneration));
        SetExportEnabled(current && _selected is not null);
        ExportAllButton.IsEnabled = current && !_exportActions.IsBusy && _catalogue.Any(source => source.Live.Count > 0);
        ExportCheckedButton.IsEnabled = !_exportActions.IsBusy && HasCurrentChecks && _checks!.SelectedCount > 0;
    }

    /// <summary>Reports live owner callbacks or independent destination-picker failures; retired failures stay with Shared.</summary>
    /// <param name="error">The original workflow or presentation failure.</param>
    private void ReportAudioExportCommandFailure(Exception error)
    {
        if (!_disposed && _workflowContext is { IsClosing: false } context)
            context.Window.ReportFailure(nameof(AudioTab), error);
    }

    /// <summary>Exports the captured sound selection and reports failures under its initiating source authority.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is null)
            {
                return;
            }

            await RunAudioExportAsync([_selected], status);
        }
        catch (Exception ex) when (!_disposed)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Exports the captured audio container while retaining the initiating source for failure presentation.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportContainer_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is null)
            {
                return;
            }

            var container = _selected.Origin == AudioOrigin.LooseFile
                ? _catalogue.FirstOrDefault(source => source.IsLooseFiles)
                : _catalogue.FirstOrDefault(source => string.Equals(
                    source.Path, _selected.SourcePath, StringComparison.OrdinalIgnoreCase));

            if (container is not null)
            {
                await RunAudioExportAsync(container.Live.ToArray(), status);
            }
        }
        catch (Exception ex) when (!_disposed)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Exports the indexed sounds through the existing job and retains source authority across the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await RunAudioExportAsync([.. _catalogue.SelectMany(source => source.Live)], status);
        }
        catch (Exception ex) when (!_disposed)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Cancels the latest admitted export without releasing its active reader early.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    /// <summary>Captures source authority before shared admission can refresh controls or open a native picker.</summary>
    /// <param name="items">The copied selected, container, catalog or checked occurrences.</param>
    /// <param name="status">The initiating command's source-bound presentation authority.</param>
    /// <param name="checkedSnapshot">Optional source retained by checked export; replacement during the picker rejects admission.</param>
    /// <returns>The complete shared action lifetime, including its picker, job and source-lease retirement.</returns>
    private Task RunAudioExportAsync(IReadOnlyList<AudioRef> items, IWindowWorkflowServices status,
        BrowserSnapshot? checkedSnapshot = null)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy || items.Count == 0) return Task.CompletedTask;
        var generation = Volatile.Read(ref _rootGeneration);
        var snapshot = Workflow.Workspace.Session.Current;
        if (snapshot is null || !CanAdmitAudioExport(snapshot, generation) ||
            checkedSnapshot is not null && !ReferenceEquals(snapshot, checkedSnapshot)) return Task.CompletedTask;
        var sourceRoot = Workflow.Workspace.Folder;
        var sourceCancellation = snapshot.CancellationToken;
        status = WindowWorkflowContext.CaptureStatus(status,
            () => !_disposed && generation == Volatile.Read(ref _rootGeneration));
        return _exportActions.RunAsync(async () =>
        {
            try { await ExportAsync(items, snapshot, generation, sourceRoot); }
            catch (OperationCanceledException) when (_disposed || sourceCancellation.IsCancellationRequested)
            {
                // An obsolete source cannot publish or admit a replacement export.
            }
            catch (Exception error) when (!_disposed) { status.ReportFailure(nameof(AudioTab), error); }
        });
    }

    /// <summary>Rejects obsolete source admission without changing cancellation of an already admitted export job.</summary>
    /// <param name="snapshot">The source captured before workflow admission.</param>
    /// <param name="generation">The original catalog revision, independent of preview and check changes.</param>
    /// <returns>Whether this exact source may open a picker or start a job.</returns>
    private bool CanAdmitAudioExport(BrowserSnapshot snapshot, long generation) =>
        !_disposed && !Workflow.IsClosing && generation == Volatile.Read(ref _rootGeneration) &&
        snapshot.CancellationToken == _catalogueCancellation && !snapshot.CancellationToken.IsCancellationRequested &&
        _folder?.IsCurrent(snapshot) == true;

    /// <summary>Plans captured sounds and transfers their file reader to the shared export owner while retaining the source.</summary>
    /// <param name="items">The initiating selection or catalog entries, independent of later filtering.</param>
    /// <param name="snapshot">The exact captured source retained before opening the picker.</param>
    /// <param name="rootGeneration">The catalog revision captured before shared admission updates native controls.</param>
    /// <param name="sourceRoot">The original root used for relative paths and failure presentation.</param>
    /// <returns>Completion after all admitted reads, writes and input retirement.</returns>
    /// <remarks>Every export retains its initiating source through completion. Source replacement during the picker rejects admission; an actual catalog reload cancels admitted work, while hidden-pane changes retain the existing behavior.</remarks>
    private async Task ExportAsync(IReadOnlyList<AudioRef> items, BrowserSnapshot snapshot,
        long rootGeneration, string? sourceRoot)
    {
        if (!CanAdmitAudioExport(snapshot, rootGeneration)) return;
        await using var sourceLease = snapshot.AcquireLease();

        // A folder picker cannot itself be cancelled. Remember which catalogue opened it so an
        // old-root export cannot begin after a shared-folder change while the picker was visible.
        var folder = await ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
            () => CanAdmitAudioExport(snapshot, rootGeneration));
        if (folder is null || !CanAdmitAudioExport(snapshot, rootGeneration))
        {
            return;
        }

        // Grouped by backing file so a run reads each .omt once instead of reopening it per sound.
        // Loose paths carry their source-tree identity, so repeated dialogue names remain distinct.
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .ToList();
        var containerNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var takenContainerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "loose" };
        foreach (var sourcePath in ordered
                     .Where(item => item.Origin != AudioOrigin.LooseFile)
                     .Select(item => item.SourcePath)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            containerNames.Add(
                sourcePath, AudioExportLayout.ContainerName(sourcePath, takenContainerNames));
        }

        var export = _export ?? throw new InvalidOperationException("The audio export presenter has not been bound to its window.");
        var reader = new AudioExportReadSession();
        Task<ExportPresentationResult<AudioExportRequest, OperationAttempt<bool>>> execution;
        try
        {
            var looseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var soundNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var requests = ordered.Select(item => PlanExport(reader, folder, item,
                looseNames, containerNames, soundNames));
            execution = export.RunAsync(new SequentialOperationRequest<AudioExportRequest, OperationAttempt<bool>>(requests),
                RecoverableExportStatus.Create<AudioExportRequest, bool>(static written => written,
                    request => ExportInputName(request, sourceRoot)),
                inputOwner: reader, cancellationToken: CancellationToken.None);
        }
        catch (Exception error)
        {
            // Rejected admission never transferred the reader to Shared.
            try { await reader.DisposeAsync(); }
            catch (Exception cleanupFailure) { throw new AggregateException(error, cleanupFailure); }
            throw;
        }

        var presentation = await execution;
        presentation.ThrowIfUnreportedFailure();
    }

    /// <summary>Reports the captured source path and exact container offset without consulting a newer catalog.</summary>
    /// <param name="request">The original planned item retained by the shared terminal result.</param>
    /// <param name="sourceRoot">The source root captured before the destination picker.</param>
    /// <returns>A relative loose path or a container path with its sound name and byte offset.</returns>
    private static string ExportInputName(AudioExportRequest request, string? sourceRoot)
    {
        if (request.Reference is not { } reference) return Path.Combine(request.OutputDirectory, request.OutputName);
        var path = sourceRoot is null ? reference.SourcePath : Path.GetRelativePath(sourceRoot, reference.SourcePath);
        return reference.Origin == AudioOrigin.LooseFile ? path : $"{path}::{reference.Name} @0x{reference.Offset:X}";
    }

    /// <summary>Preserves the GUI's collision order and recovered/loose output layout without reading a payload.</summary>
    /// <param name="reader">The job's exclusive reader, transferred on admission.</param>
    /// <param name="folder">The captured destination root.</param>
    /// <param name="item">The original sound occurrence, including recovered provenance.</param>
    /// <param name="looseNames">Reserved relative loose-file names for this plan.</param>
    /// <param name="containerNames">The stable source-path to output-folder map.</param>
    /// <param name="soundNames">Separate collision namespaces for each container and origin.</param>
    /// <returns>A request consumed by the same raw-WAVE operation as the CLI.</returns>
    private static AudioExportRequest PlanExport(
        AudioExportReadSession reader,
        string folder,
        AudioRef item,
        HashSet<string> looseNames,
        Dictionary<string, string> containerNames,
        Dictionary<string, HashSet<string>> soundNames)
    {
        string directory;
        string name;
        if (item.Origin == AudioOrigin.LooseFile)
        {
            directory = Path.Combine(folder, "loose");
            name = AudioExportLayout.LooseName(item, looseNames);
        }
        else
        {
            directory = Path.Combine(folder, containerNames[item.SourcePath]);
            if (item.Origin == AudioOrigin.Recovered)
            {
                directory = Path.Combine(directory, "recovered");
            }

            // Live and recovered sounds write to different directories, so each needs its own
            // collision namespace. Reserve the already-sanitised destination identity before the
            // writer sees it; distinct metadata such as CON/_CON or bad?/bad* can otherwise map to
            // the same portable filename and silently overwrite.
            var scope = $"{item.SourcePath}|{(int)item.Origin}";
            if (!soundNames.TryGetValue(scope, out var taken))
            {
                taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                soundNames.Add(scope, taken);
            }

            name = AudioExportLayout.SoundName(item.Name, taken);
        }

        return new AudioExportRequest(reader, item, directory, name);
    }
}
