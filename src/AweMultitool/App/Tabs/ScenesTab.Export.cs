using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Formats.Scene;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
///     The export pane. Each room is composited through <see cref="SceneCompositor" /> and written as a
///     PNG through <see cref="OmtAssetWriter" />, so what lands on disk is the image the preview shows and
///     its tree matches every other export in the tool.
/// </summary>
public sealed partial class ScenesTab
{
    /// <summary>Exports the captured scene using its selected layers and retains source authority for its status.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (_selected is not { } entry)
            {
                return;
            }

            var root = _root;
            if (root is null)
            {
                return;
            }

            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is null || _disposed || Workflow.IsClosing)
            {
                return;
            }

            // The selected export follows the layer pane. Reuse the preview only when its immutable
            // option snapshot is the one the controls still describe.
            var options = CurrentLayerOptions();
            var current = _current;
            var path = await Task.Run(() =>
            {
                var composite = current is not null && ReferenceEquals(current.Entry, entry) &&
                                SameOptions(current.Options, options)
                    ? current.Composite
                    : Compose(entry, root, options).Composite;
                return OmtAssetWriter.WriteCanvas(
                    composite.Image, entry.Stem, ExportDirectory(root, folder, entry.Path));
            });

            ExportStatus.Text = $"Wrote {Path.GetFileName(path)}.";
            status.SetStatus(ExportStatus.Text);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    /// <summary>Exports the captured scene catalog through the existing cancellable job without canceling on navigation.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            var entries = _entries;
            var root = _root;
            if (entries.Count == 0 || root is null)
            {
                return;
            }

            var folder = await Workflow.Window.PickFolderAsync();
            if (folder is null || _disposed || Workflow.IsClosing)
            {
                return;
            }

            CancelExportButton.Visibility = Visibility.Visible;
            try
            {
                await _export.RunAsync(
                    entries, "scene", (entry, token) => WriteScene(root, folder, entry, token));
            }
            finally
            {
                if (!_export.IsRunning)
                {
                    CancelExportButton.Visibility = Visibility.Collapsed;
                }
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export.Cancel();

    /// <summary>
    ///     Composites one room and writes it as a PNG. A scene that will not read or resolve is skipped so
    ///     a whole-install run still completes; the return says whether a file was produced.
    /// </summary>
    private static bool WriteScene(
        string root, string folder, SceneEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            var composite = Compose(entry, root, cancellationToken).Composite;
            if (!HasDrawableArt(composite))
            {
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            OmtAssetWriter.WriteCanvas(
                composite.Image, entry.Stem, ExportDirectory(root, folder, entry.Path));
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HasDrawableArt(SceneComposite composite) =>
        composite.HasBackground || composite.Drawn > 0;

    /// <summary>
    ///     Where one room's PNG is written: the scene's directory relative to the scanned root, under the
    ///     chosen folder, so rooms that share a stem across installs keep apart. A source that no longer
    ///     sits under the root (a reload raced the scan, another drive) writes at the folder root rather
    ///     than escaping it with a rooted or <c>..</c> path.
    /// </summary>
    private static string ExportDirectory(string root, string folder, string scenePath)
    {
        var relative = Path.GetDirectoryName(Path.GetRelativePath(root, scenePath)) ?? "";
        return relative.Length == 0 ||
               Path.IsPathRooted(relative) ||
               relative.StartsWith("..", StringComparison.Ordinal)
            ? folder
            : Path.Combine(folder, relative);
    }
}