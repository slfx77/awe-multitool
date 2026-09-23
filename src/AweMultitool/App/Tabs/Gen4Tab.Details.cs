using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool;

/// <summary>Adapts grid summary facts while the native map retains picking and the collision legend.</summary>
public sealed partial class Gen4Tab
{
    /// <summary>Retires the old summary without changing map ownership or the contextual export controls.</summary>
    private void ResetDetails() => SummaryDetails.Clear();

    /// <summary>Publishes source-bound grid metadata through the shared document presenter.</summary>
    /// <param name="render">The current parsed level and its admitted managed grid.</param>
    /// <param name="domain">The existing map identity, including source generation and level occurrence.</param>
    /// <param name="snapshot">The current source checked before map publication.</param>
    private void ShowDetails(Gen4LevelRender render, InspectionDomain domain, BrowserSnapshot snapshot) =>
        SummaryDetails.SetDocument(Gen4DetailsPresentation.Create(render.Document, render.Grid,
            render.Entry.DisplayName, render.Entry.RelativePath, domain), sourceCancellation: snapshot.CancellationToken);
}
