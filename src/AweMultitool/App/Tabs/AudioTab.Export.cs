using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using Microsoft.UI.Xaml;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Operations;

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
        var status = Workflow.CaptureStatus(() => !_disposed);
        try
        {
            await ExportDestination.PickAsync(Workflow.Window.PickFolderAsync,
                () => !_disposed && !Workflow.IsClosing);
        }
        catch (Exception error)
        {
            status.ReportFailure(nameof(AudioTab), error);
        }
    }

    /// <summary>Enables selection-dependent sound export actions together.</summary>
    /// <param name="enabled">Whether the current sound can be exported.</param>
    private void SetExportEnabled(bool enabled)
    {
        ExportSelectedButton.IsEnabled = enabled;
        ExportContainerButton.IsEnabled = enabled;
    }

    /// <summary>Exports the captured sound selection and reports failures under its initiating source authority.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is null)
            {
                return;
            }

            await ExportAsync([_selected]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Exports the captured audio container while retaining the initiating source for failure presentation.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportContainer_Click(object sender, RoutedEventArgs e)
    {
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
                await ExportAsync(container.Live);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Exports the indexed sounds through the existing job and retains source authority across the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await ExportAsync([.. _catalogue.SelectMany(source => source.Live)]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Cancels the latest admitted export without releasing its active reader early.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    /// <summary>Plans a captured sound selection and transfers its file reader to the shared export owner.</summary>
    /// <param name="items">The initiating selection or catalog entries, independent of later filtering.</param>
    /// <param name="checkedSnapshot">Optional source retained by checked export; replacement during the picker rejects admission.</param>
    /// <returns>Completion after all admitted reads, writes and input retirement.</returns>
    /// <remarks>Every export retains its initiating source through completion. Source replacement during the picker rejects admission; an actual catalog reload cancels admitted work, while hidden-pane changes retain the existing behavior.</remarks>
    private async Task ExportAsync(IReadOnlyList<AudioRef> items, BrowserSnapshot? checkedSnapshot = null)
    {
        if (items.Count == 0)
        {
            return;
        }

        await using var sourceLease = _folder?.AcquireCurrent();
        if (sourceLease is null || sourceLease.Snapshot.CancellationToken != _catalogueCancellation ||
            sourceLease.Snapshot.CancellationToken.IsCancellationRequested) return;

        // A folder picker cannot itself be cancelled. Remember which catalogue opened it so an
        // old-root export cannot begin after a shared-folder change while the picker was visible.
        var rootGeneration = Volatile.Read(ref _rootGeneration);
        var sourceRoot = Workflow.Workspace.Folder;
        var folder = await ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
            () => !_disposed && !Workflow.IsClosing);
        if (folder is null || _disposed || Workflow.IsClosing || rootGeneration != Volatile.Read(ref _rootGeneration) ||
            _folder?.IsCurrent(sourceLease.Snapshot) != true ||
            checkedSnapshot is not null && _folder?.IsCurrent(checkedSnapshot) != true)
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
        catch
        {
            // Rejected admission never transferred the reader to Shared.
            await reader.DisposeAsync();
            throw;
        }

        var presentation = await execution;
        if (_disposed || Workflow.IsClosing) return;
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
