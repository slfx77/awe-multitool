using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool;

/// <summary>Adapts the composed room summary without replacing the map's selected-object inspector.</summary>
public sealed partial class ScenesTab
{
    /// <summary>Retires the previous summary and its source cancellation registration.</summary>
    private void ResetDetails() => SummaryDetails.Clear();

    /// <summary>Publishes copied room facts and missing-art names under the existing map domain and source lifetime.</summary>
    /// <param name="render">The source-owned composition already admitted by the render job.</param>
    /// <param name="domain">The same document identity used by map picking and layer recomposition.</param>
    /// <param name="snapshot">The current source checked before map publication.</param>
    private void ShowDetails(SceneRender render, InspectionDomain domain, BrowserSnapshot snapshot) =>
        SummaryDetails.SetDocument(SceneDetailsPresentation.Create(render, domain),
            sourceCancellation: snapshot.CancellationToken);
}
