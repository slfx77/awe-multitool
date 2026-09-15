using System.Globalization;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Adapts composed room pixels and original body occurrences to shared native map presentation.</summary>
/// <remarks>Compositing remains application-owned. Picking reports clipped placement bounds rather than opaque pixels.</remarks>
internal sealed class SceneMapPresentation : IInspectionProvider<MapInspectionContext>
{
    internal const string CompositeLayerId = "scene.composite";
    private const int MaximumInspectionResults = 64;
    private static readonly object BodyGranularity = new();
    private readonly SceneBody[] _bodies;
    private readonly (int Occurrence, ScenePlacement Placement)[] _placements;

    /// <summary>Retains one completed composition, borrowing its managed pixel buffer without copying or reopening art.</summary>
    /// <param name="source">The parsed scene used by this composition.</param>
    /// <param name="composite">Completed pixels and included placements in drawing order.</param>
    /// <param name="sourceIdentity">The existing browser snapshot identity.</param>
    /// <param name="generation">That snapshot's generation.</param>
    /// <param name="catalogIdentity">The selected catalog entry, retained across layer recomposition.</param>
    /// <param name="worldId">Source-relative scene identity for coordinate matching.</param>
    /// <param name="previous">The previous composition of this entry, if any.</param>
    internal SceneMapPresentation(SceneDocument source, SceneComposite composite, object sourceIdentity,
        long generation, object catalogIdentity, string worldId, SceneMapPresentation? previous = null)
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
        Document = new MapDocument(Domain, new MapCoordinateSpace(worldId, null, "pixels"), bounds,
            [new MapLayer(CompositeLayerId, source.Name, [raster], [])]);
    }

    /// <summary>Gets the stable source/body occurrence mapping shared by unchanged recompositions.</summary>
    public InspectionDomain Domain { get; }
    /// <summary>Gets the native map without modifying the composed image used by existing exports.</summary>
    internal MapDocument Document { get; }

    /// <summary>Returns up to 64 included, resolved placement bounds front to back; hidden bodies retain their original ordinals.</summary>
    /// <remarks>Reverse compositor order determines priority. Further overlaps are omitted after the first 64 hits,
    /// matching the shared map selection limit without replacing source identities or allocating an unbounded result list.</remarks>
    /// <param name="context">Point, map-space tolerance, and current shared layer visibility.</param>
    /// <param name="cancellationToken">Cancellation checked before and during the bounded placement scan.</param>
    /// <returns>At most 64 bounds candidates in reverse drawing order; alpha occlusion is not inferred.</returns>
    public IReadOnlyList<InspectionResult> Query(MapInspectionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!context.VisibleLayers.Contains(CompositeLayerId) || !Contains(Document.Bounds, context.Point, 0)) return [];
        var results = new List<InspectionResult>(MaximumInspectionResults);
        for (var index = _placements.Length - 1; index >= 0 && results.Count < MaximumInspectionResults; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (occurrence, placement) = _placements[index];
            if (VisibleBounds(placement) is { } bounds && Contains(bounds, context.Point, context.Tolerance))
                results.Add(new InspectionResult(new InspectionTarget(Domain, occurrence), InspectionHitKind.Bounds));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return results.AsReadOnly();
    }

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
            new("Hit evidence", "placement bounds; transparent pixels and occlusion are not tested")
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

    /// <summary>Tests a half-open source rectangle with an explicit map-space pick tolerance.</summary>
    private static bool Contains(MapRectangle bounds, MapPoint point, double tolerance) =>
        point.X >= bounds.X - tolerance && point.Y >= bounds.Y - tolerance &&
        point.X < bounds.X + bounds.Width + tolerance && point.Y < bounds.Y + bounds.Height + tolerance;
}
