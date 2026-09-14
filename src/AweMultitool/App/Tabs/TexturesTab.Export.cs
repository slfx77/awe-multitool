using Microsoft.UI.Xaml.Controls;
using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using System.Runtime.ExceptionServices;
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

            // Capture preview pixels before the picker, but serialize their write with every other export.
            await ExportAsync([selected], _selectedImage);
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

    /// <summary>Requests cancellation of the latest admitted export without changing the browser selection.</summary>
    /// <param name="sender">The existing cancel command.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    /// <summary>Captures the output plan and runs it through the shared serialized owner.</summary>
    /// <param name="items">The selected, visible or complete reference snapshot captured before the picker.</param>
    /// <param name="preparedImage">Optional preview pixels for the single selected image, retained across source replacement.</param>
    /// <returns>Completion after writes retire and the current result has been presented.</returns>
    /// <remarks>Source navigation does not cancel accepted exports. Existing batch decode failures remain skipped results; unexpected and prepared-image failures keep their original failure reporting.</remarks>
    private async Task ExportAsync(IReadOnlyList<CanvasRef> items, CanvasImage? preparedImage = null)
    {
        if (items.Count == 0) return;
        var folder = await Workflow.Window.PickFolderAsync();
        if (folder is null || _disposed || Workflow.IsClosing) return;

        // Preserve source grouping, occurrence ordering, and one managed container cache per job.
        var cache = new TextureSourceCache();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = items
            .OrderBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Offset)
            .Select(item => new TextureExportRequest(item, folder, cache, taken, preparedImage));
        var request = new SequentialOperationRequest<TextureExportRequest, bool>(ordered);
        var export = _export ?? throw new InvalidOperationException("The texture export presenter has not been bound to its window.");
        var presentation = await export.RunAsync(request, cancellationToken: CancellationToken.None);
        if (_disposed || Workflow.IsClosing) return;
        var result = presentation.Operation;
        List<Exception> failures = [.. presentation.PresentationFailures, .. result.PresentationFailures];
        if (result.CancellationFailure is { } cancellationFailure) failures.Add(cancellationFailure);
        if (result.CleanupFailure is { } cleanupFailure) failures.Add(cleanupFailure);
        if (result.ExecutionFailure is { } executionFailure && result.Outcome == OperationJobOutcome.Faulted &&
            (failures.Count != 0 || preparedImage is not null || executionFailure is not (IOException or
                UnauthorizedAccessException or InvalidDataException or ArgumentException)))
            failures.Add(executionFailure);
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Texture export failed.", failures);
    }
}
