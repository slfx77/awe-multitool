using Microsoft.UI.Xaml.Controls;
using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
///     The details pane and the export pane. Images are written through <see cref="OmtAssetWriter" />, so
///     the tree matches what the <c>canvas</c> verb produces.
/// </summary>
public sealed partial class TexturesTab
{
    private void UpdateDetails(CanvasRef reference, CanvasImage image)
    {
        UiText.SetValue(DetailsName, TextBlock.TextProperty, reference.Name);
        DetailsFacts.Children.Clear();

        var origin = reference.Origin switch
        {
            CanvasOrigin.Recovered => "recovered from free space",
            CanvasOrigin.LooseFile => "loose file",
            _ => "live chunk"
        };

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Source", origin);
        TabChrome.AddFact(
            DetailsFacts,
            reference.Origin == CanvasOrigin.LooseFile ? "File" : "Container",
            Path.GetFileName(reference.SourcePath));

        if (reference.ChunkId >= 0)
        {
            TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Chunkid", reference.ChunkId.ToString(CultureInfo.CurrentCulture));
        }

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Dimensions", $"{image.Width} × {image.Height}");

        if (reference.Info is { } info)
        {
            AddFormatFacts(info);
        }

        if (reference.Length > 0)
        {
            TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Storedbytes",
                reference.Length.ToString("N0", CultureInfo.CurrentCulture));
        }

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Decodedbytes", image.Rgba.Length.ToString("N0", CultureInfo.CurrentCulture));

        DetailsNote.Text = reference.Origin == CanvasOrigin.Recovered
            ? "This image is not in the container's directory. It survives in space the editor " +
              "released without clearing."
            : "";
        DetailsNote.Visibility = DetailsNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    ///     The facts an image declares. Depth and transparency come from any store; the rest describe
    ///     how a container packed its pixels and are absent for a loose file rather than faked as zero.
    /// </summary>
    private void AddFormatFacts(CanvasInfo info)
    {
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Depth", $"{info.Depth}-bit");
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Transparency", info.Transparency switch
        {
            TransparencyKind.ColorKey => "keyed",
            TransparencyKind.AlphaChannel => "alpha channel",
            _ => "none"
        });

        if (info.Omt is not { } omt)
        {
            return;
        }

        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Packunit", $"{omt.PackUnitSize} byte(s)");
        TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Rowbytes", omt.RowBytes.ToString("N0", CultureInfo.CurrentCulture));

        // 1602 of 1614 canvases carry no palette, so the row is noise unless there is one.
        if (omt.PaletteKind != "none")
        {
            TabChrome.AddLocalizedFact(DetailsFacts, "Fact.Palette", $"{omt.PaletteKind}, {omt.PaletteEntries} entries");
        }
    }

    /// <summary>Exports the selected image and attributes late failures to the source captured before the output picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            var selected = _selected;
            if (selected is null)
            {
                return;
            }

            // The preview already decoded these pixels, so write them rather than decoding again.
            if (_selectedImage is { } image)
            {
                var folder = await Workflow.Window.PickFolderAsync();
                if (folder is null || _disposed || Workflow.IsClosing)
                {
                    return;
                }

                // These captured pixels belong to the explicit export even if the browser changes source.
                var path = await Task.Run(() =>
                    OmtAssetWriter.WriteCanvas(image, selected.Name, DirectoryFor(folder, selected)), CancellationToken.None);
                ExportStatus.Text = $"Wrote {Path.GetFileName(path)}.";
                return;
            }

            await ExportAsync([selected]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Exports the visible image references through the existing job with captured failure authority.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportShown_Click(object sender, RoutedEventArgs e)
    {
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            await ExportAsync([.. _gallery.Select(item => item.Reference)]);
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    /// <summary>Exports the current indexed image references while retaining their initiating source for failure presentation.</summary>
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
            status.ReportFailure(nameof(TexturesTab), ex);
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export.Cancel();

    private async Task ExportAsync(IReadOnlyList<CanvasRef> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing)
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
            var cache = new TextureSourceCache();
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await _export.RunAsync(ordered, "image", (item, _) => WriteOne(cache, folder, item, taken));
        }
        finally
        {
            if (!_export.IsRunning)
            {
                CancelExportButton.Visibility = Visibility.Collapsed;
            }
        }
    }

    /// <summary>
    ///     Where one image is written. Always a subfolder per container: canvas names repeat both across
    ///     containers and within one, so a flat export would silently overwrite.
    /// </summary>
    /// <remarks>
    ///     A loose file mirrors its own directory below <c>loose/</c> for the same reason. The first two
    ///     generations keep their handful of images in one place, but a generation-3 tree holds the same
    ///     stem under many directories, and flattening those would lose all but the last.
    /// </remarks>
    private static string DirectoryFor(string folder, CanvasRef item)
    {
        if (item.Origin == CanvasOrigin.LooseFile)
        {
            var loose = Path.Combine(folder, "loose");
            return item.RelativeDirectory.Length > 0
                ? Path.Combine(loose, item.RelativeDirectory)
                : loose;
        }

        var directory = Path.Combine(folder, Path.GetFileNameWithoutExtension(item.SourcePath));
        return item.Origin == CanvasOrigin.Recovered
            ? Path.Combine(directory, "recovered")
            : directory;
    }

    private static bool WriteOne(
        TextureSourceCache sources, string folder, CanvasRef item, HashSet<string> taken)
    {
        var directory = DirectoryFor(folder, item);

        // Every export is a PNG, so two loose sources differing only by extension would land on the
        // same file — Nighty Nightmare ships nine such pairs as both a JPEG and a Targa. The first
        // keeps the plain name and later ones carry their source extension.
        var name = item.Name;
        if (!taken.Add(Path.Combine(directory, name)) && item.Origin == CanvasOrigin.LooseFile)
        {
            name += Path.GetExtension(item.SourcePath);
        }

        try
        {
            OmtAssetWriter.WriteCanvas(sources.Decode(item), name, directory);
            return true;
        }
        catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
        {
            return false;
        }
    }
}
