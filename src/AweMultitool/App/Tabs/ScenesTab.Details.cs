using System.Globalization;
using AweMultitool.Core.Formats.Scene;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
/// The details pane: what one composited room is, how it was built, and any art the reader was asked
/// for and could not resolve.
/// </summary>
public sealed partial class ScenesTab
{
    private void ResetDetails()
    {
        DetailsName.Text = "Nothing selected";
        DetailsCaption.Visibility = Visibility.Collapsed;
        DetailsFacts.Children.Clear();
        MissingPanel.Children.Clear();
        MissingSection.Visibility = Visibility.Collapsed;
        DetailsNote.Visibility = Visibility.Collapsed;
    }

    private void SetCaption(string text)
    {
        DetailsCaption.Text = text;
        DetailsCaption.Visibility = Visibility.Visible;
    }

    private void SetNote(string text)
    {
        DetailsNote.Text = text;
        DetailsNote.Visibility = Visibility.Visible;
    }

    private void ShowDetails(SceneRender render)
    {
        ResetDetails();

        var document = render.Document;
        var composite = render.Composite;
        var image = composite.Image;

        DetailsName.Text = render.Entry.Stem;
        SetCaption(render.Entry.RelativePath);

        TabChrome.AddFact(DetailsFacts, "Generation",
            document.Generation == SceneGeneration.Generation3 ? "3 (loose art)" : "2 (container art)");
        TabChrome.AddFact(DetailsFacts, "Records",
            document.Records.Count.ToString("N0", CultureInfo.CurrentCulture));
        TabChrome.AddFact(DetailsFacts, "Room", $"{image.Width} × {image.Height}");
        TabChrome.AddFact(DetailsFacts, "Background", composite.HasBackground ? "yes" : "none");
        TabChrome.AddFact(DetailsFacts, "Layers drawn",
            composite.Drawn.ToString("N0", CultureInfo.CurrentCulture));

        if (composite.MissingArt > 0)
        {
            TabChrome.AddFact(DetailsFacts, "Layers missing art",
                composite.MissingArt.ToString("N0", CultureInfo.CurrentCulture));
        }

        // Meaningful only for generation 2, where the art is a sibling container; generation 3 draws
        // from loose files and reports zero, which would read as a broken scene rather than a fact.
        if (document.Generation == SceneGeneration.Generation2)
        {
            TabChrome.AddFact(DetailsFacts, "Canvases in container",
                render.CanvasCount.ToString("N0", CultureInfo.CurrentCulture));
        }

        ShowMissing(render.Missing);

        if (!document.IsComplete)
        {
            SetNote("The record stream did not close on the file's end, so some records were left " +
                    "unread. The room drew from what was read.");
        }
    }

    /// <summary>
    /// The names the art library could not produce. The backdrop probe is dropped — generation 3 has
    /// no named backdrop, so every generation-3 room would otherwise list a phantom <c>background</c>
    /// miss — and the "Background" fact above carries that state instead. Capped so a dress-up room
    /// that names dozens of frames it never shipped does not fill the pane.
    /// </summary>
    private void ShowMissing(IReadOnlyList<string> missing)
    {
        var names = missing
            .Where(name => !string.Equals(
                name, SceneArtLibrary.BackgroundName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (names.Count == 0)
        {
            return;
        }

        const int limit = 24;
        foreach (var name in names.Take(limit))
        {
            MissingPanel.Children.Add(Dimmed(name));
        }

        if (names.Count > limit)
        {
            MissingPanel.Children.Add(Dimmed($"+{names.Count - limit} more"));
        }

        MissingSection.Visibility = Visibility.Visible;
    }

    private static TextBlock Dimmed(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.6,
    };
}
