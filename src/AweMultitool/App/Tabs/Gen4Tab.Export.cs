using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using Microsoft.UI.Xaml;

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

            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is not null && !_disposed && !Workflow.IsClosing)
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

            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is not null && !_disposed && !Workflow.IsClosing)
            {
                await ExportAsync(entries, folder, status);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Runs the existing captured grid export while retaining its pre-picker status authority.</summary>
    /// <param name="entries">Grid entries captured by the initiating workflow action.</param>
    /// <param name="folder">The independently selected output folder.</param>
    /// <param name="status">The initiating source's status service, without recapturing a replacement source.</param>
    /// <returns>Completion after export and restoration of the existing workflow controls.</returns>
    private async Task ExportAsync(IReadOnlyList<Gen4LevelEntry> entries, string folder,
        Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        var root = _root;
        if (root is null)
        {
            return;
        }

        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = false;
        CancelExportButton.Visibility = Visibility.Visible;
        try
        {
            await _export.RunAsync(
                entries,
                "walk grid",
                (entry, token) => WriteGrid(entry, folder, token));
            status.SetStatus(ExportStatus.Text);
        }
        finally
        {
            if (!_export.IsRunning)
            {
                CancelExportButton.Visibility = Visibility.Collapsed;
            }

            ExportSelectedButton.IsEnabled = _selected?.HasWalkGrid == true;
            ExportAllButton.IsEnabled = _entries.Any(entry => entry.HasWalkGrid);
        }
    }

    private static bool WriteGrid(
        Gen4LevelEntry entry, string outputRoot, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = LevelFile.Parse(File.ReadAllBytes(entry.Path), Path.GetFileName(entry.Path));
            if (!document.HasWalkGrid)
            {
                return false;
            }

            var image = Gen4WalkGridRenderer.Render(document, cancellationToken).Image;
            var relative = Path.ChangeExtension(entry.RelativePath, ".png");
            var destination = ArchiveExtractionPath.Resolve(outputRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            ImageWriter.WritePng(destination, image.Width, image.Height, image.Rgba);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export.Cancel();
}
