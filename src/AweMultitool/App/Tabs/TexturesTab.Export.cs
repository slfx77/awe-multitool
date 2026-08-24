using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
/// The details pane and the export pane. Images are written through <see cref="OmtAssetWriter"/>, so
/// the tree matches what the <c>canvas</c> verb produces.
/// </summary>
public sealed partial class TexturesTab
{
    private void UpdateDetails(CanvasRef reference, CanvasImage image)
    {
        DetailsName.Text = reference.Name;
        DetailsFacts.Children.Clear();

        var origin = reference.Origin switch
        {
            CanvasOrigin.Recovered => "recovered from free space",
            CanvasOrigin.LooseFile => "loose file",
            _ => "live chunk",
        };

        TabChrome.AddFact(DetailsFacts, "Source", origin);
        TabChrome.AddFact(
            DetailsFacts,
            reference.Origin == CanvasOrigin.LooseFile ? "File" : "Container",
            Path.GetFileName(reference.SourcePath));

        if (reference.ChunkId >= 0)
        {
            TabChrome.AddFact(DetailsFacts, "Chunk id", reference.ChunkId.ToString(CultureInfo.CurrentCulture));
        }

        TabChrome.AddFact(DetailsFacts, "Dimensions", $"{image.Width} × {image.Height}");

        if (reference.Info is { } info)
        {
            AddFormatFacts(info, reference.Origin);
        }

        if (reference.Length > 0)
        {
            TabChrome.AddFact(DetailsFacts, "Stored bytes", reference.Length.ToString("N0", CultureInfo.CurrentCulture));
        }

        TabChrome.AddFact(DetailsFacts, "Decoded bytes", image.Rgba.Length.ToString("N0", CultureInfo.CurrentCulture));

        DetailsNote.Text = reference.Origin == CanvasOrigin.Recovered
            ? "This image is not in the container's directory. It survives in space the editor " +
              "released without clearing."
            : "";
        DetailsNote.Visibility = DetailsNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddFormatFacts(CanvasInfo info, CanvasOrigin origin)
    {
        if (origin == CanvasOrigin.LooseFile)
        {
            return;
        }

        TabChrome.AddFact(DetailsFacts, "Depth", $"{info.Depth}-bit");
        TabChrome.AddFact(DetailsFacts, "Pack unit", $"{info.PackUnitSize} byte(s)");
        TabChrome.AddFact(DetailsFacts, "Row bytes", info.RowBytes.ToString("N0", CultureInfo.CurrentCulture));
        TabChrome.AddFact(DetailsFacts, "Transparency", info.HasTransparency ? "keyed" : "none");

        // 1602 of 1614 canvases carry no palette, so the row is noise unless there is one.
        if (info.PaletteKind != "none")
        {
            TabChrome.AddFact(
                DetailsFacts, "Palette", $"{info.PaletteKind}, {info.PaletteEntries} entries");
        }
    }

    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_selected is null)
            {
                return;
            }

            // The preview already decoded these pixels, so write them rather than decoding again.
            if (_selectedImage is { } image)
            {
                var folder = await TabChrome.PickFolderAsync();
                if (folder is null)
                {
                    return;
                }

                var path = await Task.Run(
                    () => OmtAssetWriter.WriteCanvas(image, _selected.Name, DirectoryFor(folder, _selected)));
                ExportStatus.Text = $"Wrote {Path.GetFileName(path)}.";
                return;
            }

            await ExportAsync([_selected]);
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private async void ExportShown_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ExportAsync([.. _gallery.Select(item => item.Reference)]);
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ExportAsync([.. _catalogue.SelectMany(source => source.Live)]);
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(TexturesTab), ex);
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export.Cancel();

    private async Task ExportAsync(IReadOnlyList<CanvasRef> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var folder = await TabChrome.PickFolderAsync();
        if (folder is null)
        {
            return;
        }

        // Grouped by container so a run reads each .omt once instead of once per image.
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .ToList();

        CancelExportButton.Visibility = Visibility.Visible;
        try
        {
            var cache = new ContainerCache();
            await _export.RunAsync(ordered, "image", (item, _) => WriteOne(cache, folder, item));
        }
        finally
        {
            CancelExportButton.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Where one image is written. Always a subfolder per container: canvas names repeat both across
    /// containers and within one, so a flat export would silently overwrite.
    /// </summary>
    private static string DirectoryFor(string folder, CanvasRef item)
    {
        var directory = item.Origin == CanvasOrigin.LooseFile
            ? Path.Combine(folder, "png")
            : Path.Combine(folder, Path.GetFileNameWithoutExtension(item.SourcePath));

        return item.Origin == CanvasOrigin.Recovered
            ? Path.Combine(directory, "recovered")
            : directory;
    }

    private static bool WriteOne(ContainerCache cache, string folder, CanvasRef item)
    {
        var directory = DirectoryFor(folder, item);

        try
        {
            var image = item.Origin == CanvasOrigin.LooseFile
                ? CanvasCatalog.DecodeLoose(item.SourcePath)
                : CanvasCatalog.Decode(item, cache.Read(item.SourcePath));

            OmtAssetWriter.WriteCanvas(image, item.Name, directory);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>Holds the container currently being exported from, so a run reads it once.</summary>
    private sealed class ContainerCache
    {
        private string? _path;
        private byte[]? _bytes;

        public byte[] Read(string path)
        {
            if (!string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
            {
                _bytes = File.ReadAllBytes(path);
                _path = path;
            }

            return _bytes!;
        }
    }
}
