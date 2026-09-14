using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using Microsoft.UI.Xaml;

namespace AweMultitool;

public sealed partial class Gen4Tab
{
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_selected is not { HasWalkGrid: true } entry)
            {
                return;
            }

            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is not null && !_disposed && !Workflow.IsClosing)
            {
                await ExportAsync([entry], folder);
            }
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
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
                await ExportAsync(entries, folder);
            }
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    private async Task ExportAsync(IReadOnlyList<Gen4LevelEntry> entries, string folder)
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
            Workflow.Window.SetStatus(ExportStatus.Text);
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