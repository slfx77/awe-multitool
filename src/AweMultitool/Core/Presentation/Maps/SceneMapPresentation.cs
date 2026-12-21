using System.Globalization;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Adapts composed room pixels and original body occurrences to shared native map presentation.</summary>
/// <remarks>Compositing and descriptions remain application-owned. Shared picking uses captured source alpha,
/// retaining qualified bounds fallback only where the producer cannot supply coverage.</remarks>
internal sealed class SceneMapPresentation : IInspectionProvider<MapInspectionContext>
{
    internal const string CompositeLayerId = "scene.composite";
    private static readonly object BodyGranularity = new();
    private readonly SceneBody[] _bodies;
    private readonly (int Occurrence, ScenePlacement Placement)[] _placements;
    private readonly MapRasterInspection _inspection;

    /// <summary>Retains one completed composition, borrowing its managed pixel buffer without copying or reopening art.</summary>
    /// <param name="source">The parsed scene used by this composition.</param>
    /// <param name="composite">Completed pixels and included placements in drawing order.</param>
    /// <param name="sourceIdentity">The existing browser snapshot identity.</param>
    /// <param name="generation">That snapshot's generation.</param>
    /// <param name="catalogIdentity">The selected catalog entry, retained across layer recomposition.</param>
    /// <param name="worldId">Source-relative scene identity for coordinate matching.</param>
    /// <param name="previous">The previous composition of this entry, if any.</param>
    /// <param name="overlays">Optional qualified source overlays, independently switchable above the room.</param>
    internal SceneMapPresentation(SceneDocument source, SceneComposite composite, object sourceIdentity,
        long generation, object catalogIdentity, string worldId, SceneMapPresentation? previous = null,
        IReadOnlyList<MapLayer>? overlays = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(composite);
        _bodies = source.Records.Select(SceneBody.TryParse).OfType<SceneBody>().ToArray();
        var indices = new Dictionary<SceneRecord, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < _bodies.Length; index++) indices.Add(_bodies[index].Record, index);
        _placements = composite.Placements.Select(placement =>
            (indices[placement.Body.Record], placement)).ToArray();
        var sameMapping = previous is not null && ReferenceEquals(previous.Domain.SourceIdentity, sourceIdentity) &&
            previous.Domain.SourceGeneration == generation && ReferenceEquals(previous.Domain.CatalogIdentity, catalogIdentity) &&
            _bodies.Select(body => (body.Record.Offset, body.Record.Code, body.Record.Version))
                .SequenceEqual(previous._bodies.Select(body => (body.Record.Offset, body.Record.Code, body.Record.Version)));
        Domain = sameMapping ? previous!.Domain : new InspectionDomain(sourceIdentity, generation,
            catalogIdentity, new object(), BodyGranularity, _bodies.Length);
        var bounds = new MapRectangle(0, 0, composite.Image.Width, composite.Image.Height);
        var raster = new MapRaster(new DecodedImage(composite.Image.Width, composite.Image.Height, composite.Image.Rgba), bounds);
        var layers = new List<MapLayer> { new(CompositeLayerId, source.Name, [raster], []) };
        if (overlays is not null) layers.AddRange(overlays);
        Document = new MapDocument(Domain, new MapCoordinateSpace(worldId, null, "pixels"), bounds, layers);
        var inspectionPlacements = _placements.Where(item => item.Placement is { Resolved: true, Width: > 0, Height: > 0 })
            .Select(item => new MapRasterInspectionPlacement(new InspectionTarget(Domain, item.Occurrence), CompositeLayerId,
                new MapRectangle(item.Placement.X, item.Placement.Y, item.Placement.Width, item.Placement.Height),
                item.Placement.Coverage)).ToArray();
        _inspection = new MapRasterInspection(Domain, bounds, inspectionPlacements);
    }

    /// <summary>Gets the stable source/body occurrence mapping shared by unchanged recompositions.</summary>
    public InspectionDomain Domain { get; }
    /// <summary>Gets the native map without modifying the composed image used by existing exports.</summary>
    internal MapDocument Document { get; }
    internal IReadOnlyList<SceneBody> Bodies => _bodies;

    /// <summary>Returns visible source-pixel contributors through the shared painter-order inspector.</summary>
    /// <remarks>Transparent pixels do not hit; exact opaque pixels hide bodies behind them. Partial alpha and
    /// explicitly qualified bounds remain selectable. Hidden bodies retain their original occurrence ordinals.</remarks>
    /// <param name="context">Point, map-space tolerance, and current shared layer visibility.</param>
    /// <param name="cancellationToken">Cancellation checked before and during the bounded placement scan.</param>
    /// <returns>At most 64 original occurrence targets with exact raster or qualified bounds evidence.</returns>
    public IReadOnlyList<InspectionResult> Query(MapInspectionContext context, CancellationToken cancellationToken = default) =>
        _inspection.Query(context, cancellationToken);

    /// <summary>Describes the original body, including repeated art names and currently hidden occurrences.</summary>
    /// <param name="target">A target belonging to this exact source and occurrence mapping.</param>
    /// <returns>Source record metadata and the currently drawn bounds, when available.</returns>
    /// <exception cref="ArgumentException">The target belongs to another source mapping.</exception>
    public MapInspectionDetails Describe(InspectionTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!ReferenceEquals(target.Domain, Domain)) throw new ArgumentException("The target belongs to another scene.", nameof(target));
        var body = _bodies[target.OccurrenceIndex];
        var placement = _placements.FirstOrDefault(item => item.Occurrence == target.OccurrenceIndex).Placement;
        var bounds = placement is null ? null : VisibleBounds(placement);
        var visibility = placement switch
        {
            null => "hidden",
            { Resolved: true } => "included",
            _ => "missing art"
        };
        return new MapInspectionDetails(body.Art.Length == 0 ? $"record 0x{body.Record.Offset:X}" : body.Art,
        [
            new("Record", $"{body.Record.Code} @ 0x{body.Record.Offset:X}"),
            new("Occurrence", target.OccurrenceIndex.ToString(CultureInfo.InvariantCulture)),
            new("Version", body.Record.Version.ToString(CultureInfo.InvariantCulture)),
            new("Art", body.Art),
            new("Position", string.Create(CultureInfo.InvariantCulture, $"{body.X:G9}, {body.Y:G9}")),
            new("Depth", body.Depth.ToString("G9", CultureInfo.InvariantCulture)),
            new("Visibility", visibility),
            new("Hit evidence", placement?.Coverage is not null
                ? "source alpha from composed art; transparent pixels excluded and opaque pixels occlude"
                : "placement bounds; " + (placement?.CoverageUnavailableReason ?? "source-alpha coverage unavailable"))
        ], bounds);
    }

    /// <summary>Clips a resolved placement to the actual room raster; overhanging art is not pickable outside it.</summary>
    /// <param name="placement">An included compositor placement.</param>
    /// <returns>The nonempty visible rectangle, or null for missing or fully clipped art.</returns>
    private MapRectangle? VisibleBounds(ScenePlacement placement)
    {
        if (!placement.Resolved || placement.Width <= 0 || placement.Height <= 0) return null;
        var left = Math.Max(0, placement.X);
        var top = Math.Max(0, placement.Y);
        var right = Math.Min(Document.Bounds.Width, (double)placement.X + placement.Width);
        var bottom = Math.Min(Document.Bounds.Height, (double)placement.Y + placement.Height);
        return right > left && bottom > top ? new MapRectangle(left, top, right - left, bottom - top) : null;
    }
}
