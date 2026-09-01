using System.Globalization;
using Microsoft.UI.Xaml;

namespace AweMultitool;

public sealed partial class Gen4Tab
{
    private void ResetDetails()
    {
        DetailsName.Text = "Nothing selected";
        DetailsCaption.Visibility = Visibility.Collapsed;
        DetailsFacts.Children.Clear();
        DetailsNote.Visibility = Visibility.Collapsed;
    }

    private void ShowDetails(Gen4LevelRender render)
    {
        ResetDetails();

        var document = render.Document;
        var grid = render.Grid;
        DetailsName.Text = render.Entry.DisplayName;
        DetailsCaption.Text = render.Entry.RelativePath;
        DetailsCaption.Visibility = Visibility.Visible;

        TabChrome.AddFact(DetailsFacts, "Generation", "4");
        TabChrome.AddFact(
            DetailsFacts, "Objects", document.Objects.Count.ToString("N0", CultureInfo.CurrentCulture));
        TabChrome.AddFact(
            DetailsFacts,
            "Properties",
            document.Objects.Sum(entity => entity.Properties.Count)
                .ToString("N0", CultureInfo.CurrentCulture));
        TabChrome.AddFact(DetailsFacts, "File", document.IsComplete ? "byte-exact" :
            $"{document.BytesConsumed:N0} of {document.Length:N0} bytes");
        TabChrome.AddFact(DetailsFacts, "Grid", "512 × 512");
        TabChrome.AddFact(
            DetailsFacts, "Marked", grid.MarkedCells.ToString("N0", CultureInfo.CurrentCulture));

        if (grid.ObjectMarkers.Count > 0)
        {
            TabChrome.AddFact(
                DetailsFacts,
                "3D object markers",
                grid.ObjectMarkers.Count.ToString("N0", CultureInfo.CurrentCulture));
        }

        for (var value = 1; value <= 4; value++)
        {
            TabChrome.AddFact(
                DetailsFacts,
                $"Group {value}",
                grid.CellCounts[value].ToString("N0", CultureInfo.CurrentCulture));
        }

        if (grid.UnknownCells > 0)
        {
            TabChrome.AddFact(
                DetailsFacts,
                "Unknown values",
                grid.UnknownCells.ToString("N0", CultureInfo.CurrentCulture));
        }

        if (grid.MarkedBounds is { } bounds)
        {
            TabChrome.AddFact(
                DetailsFacts,
                "Marked bounds",
                $"({bounds.X}, {bounds.Y})–({bounds.Right}, {bounds.Bottom}) · " +
                $"{bounds.Width} × {bounds.Height}");
            var markerNote = grid.ObjectMarkers.Count == 0
                ? ""
                : " Markers are authored initial positions; scripts can relocate objects, and a " +
                  "marker need not touch collision.";
            SetNote("The raster is shown in stored row-major orientation. Values 1–4 are collision " +
                    "group IDs that scripts can enable or clear; colours and marker styling are " +
                    "display choices." + markerNote);
        }
        else
        {
            var markerNote = grid.ObjectMarkers.Count == 0
                ? ""
                : " White markers are authored initial object positions; scripts can move them.";
            SetNote("The engine still serializes the fixed-capacity grid for this HUD or menu level, " +
                    "but every collision cell is zero." + markerNote);
        }
    }

    private void SetNote(string text)
    {
        DetailsNote.Text = text;
        DetailsNote.Visibility = Visibility.Visible;
    }
}
