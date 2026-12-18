using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>The one Unused Content page, shown in the Data tabs of the folder or the archive that is open.</summary>
/// <param name="page">The page; it keeps its input and its scan while it moves.</param>
internal sealed class UnusedContentPage(RecoveryTab page)
{
    private Border? _place;

    /// <summary>Creates an empty place for the page in one Data workspace.</summary>
    /// <returns>The place; it stays empty until <see cref="ShowIn" /> names it.</returns>
    internal static Border CreatePlace() => new();

    /// <summary>Moves the page into the place that is on screen.</summary>
    /// <param name="place">A place from <see cref="CreatePlace" />.</param>
    /// <param name="source">The open folder or container to look in, or null when the open source holds none.</param>
    internal void ShowIn(Border place, string? source)
    {
        page.OfferInput(source);
        if (ReferenceEquals(_place, place)) return;
        if (_place is not null) _place.Child = null;
        _place = place;
        place.Child = page;
    }
}
