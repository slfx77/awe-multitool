using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

public sealed partial class Gen4Tab
{
    /// <summary>Exports the selected walk grid and carries its pre-picker status authority into the existing job.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is not { HasWalkGrid: true } entry)
            {
                return;
            }

            var generation = _catalogGeneration;
            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is not null && !_disposed && !Workflow.IsClosing && generation == _catalogGeneration)
            {
                await ExportAsync([entry], folder, status);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Exports the captured walk grids with status authority retained across the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            var entries = _entries.Where(entry => entry.HasWalkGrid).ToList();
            if (entries.Count == 0)
            {
                return;
            }

            var generation = _catalogGeneration;
            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is not null && !_disposed && !Workflow.IsClosing && generation == _catalogGeneration)
            {
                await ExportAsync(entries, folder, status);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Admits captured grids to the shared job and presents completion only for the current export.</summary>
    /// <param name="entries">Grid entries captured by the initiating workflow action.</param>
    /// <param name="folder">The independently selected output folder.</param>
    /// <param name="status">The initiating source's status service, without recapturing a replacement source.</param>
    /// <returns>Completion after export and restoration of the existing workflow controls.</returns>
    private async Task ExportAsync(IReadOnlyList<Gen4LevelEntry> entries, string folder,
        Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        if (_disposed || Workflow.IsClosing || _root is null) return;
        var export = _export ?? throw new InvalidOperationException("The grid export presenter has not been bound to its window.");
        var revision = ++_exportRevision;
        status = WindowWorkflowContext.CaptureStatus(status, () => !_disposed && revision == _exportRevision);
        _exportUiActive = true;
        try
        {
            ExportSelectedButton.IsEnabled = false;
            ExportAllButton.IsEnabled = false;
            if (_disposed || revision != _exportRevision) return;
            var requests = entries.Select(entry => new Gen4GridExportRequest(entry.Path, folder, entry.RelativePath));
            var presentation = await export.RunAsync(new SequentialOperationRequest<Gen4GridExportRequest, bool>(requests));
            if (_disposed || Workflow.IsClosing) return;
            presentation.ThrowIfUnreportedFailure(static error =>
                error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException);
            if (revision == _exportRevision) status.SetStatus(ExportStatus.Text);
        }
        catch (Exception error)
        {
            status.ReportFailure(nameof(Gen4Tab), error);
        }
        finally
        {
            if (!_disposed && !Workflow.IsClosing && revision == _exportRevision)
            {
                _exportUiActive = false;
                ExportSelectedButton.IsEnabled = _selected?.HasWalkGrid == true;
                if (!_disposed && !Workflow.IsClosing && revision == _exportRevision)
                    ExportAllButton.IsEnabled = _entries.Any(entry => entry.HasWalkGrid);
            }
        }
    }

    /// <summary>Requests cancellation without releasing admitted inputs or hiding terminal accounting early.</summary>
    /// <param name="sender">The existing cancel button.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
