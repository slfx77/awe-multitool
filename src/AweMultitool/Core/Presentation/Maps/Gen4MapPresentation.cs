using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Gen4;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Adapts the unchanged stored walk-grid raster and optional authored markers to shared native maps.</summary>
/// <remarks>Cell ordinals precede every original object ordinal, including objects whose markers are hidden.</remarks>
internal sealed class Gen4MapPresentation : IInspectionProvider<MapInspectionContext>
{
    internal const string GridLayerId = "gen4.grid";
    private const int MaximumMarkerResults = 63;
    private static readonly object CellAndObjectGranularity = new();
    private readonly LevelDocument _source;
    private readonly (int Occurrence, Gen4ObjectMarker Marker)[] _markers;

    /// <summary>Borrows one completed raster while retaining the reader's raw collision bytes and exact object mapping.</summary>
    /// <param name="source">Parsed level that produced the grid.</param>
    /// <param name="grid">Existing renderer output, including only displayed object markers.</param>
    /// <param name="sourceIdentity">The existing browser snapshot identity.</param>
    /// <param name="generation">That snapshot's generation.</param>
    /// <param name="catalogIdentity">Selected catalog entry retained across marker changes.</param>
    /// <param name="worldId">The source-relative level identity.</param>
    /// <param name="previous">Prior presentation of the same entry, if any.</param>
    internal Gen4MapPresentation(LevelDocument source, Gen4WalkGridRender grid, object sourceIdentity,
        long generation, object catalogIdentity, string worldId, Gen4MapPresentation? previous = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        if (source.WalkGrid.Length != LevelDocument.WalkGridBytes)
            throw new ArgumentException("Map inspection requires one complete stored walk grid.", nameof(source));
        _source = source;
        var indices = new Dictionary<LevelObject, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < source.Objects.Count; index++) indices.Add(source.Objects[index], index);
        _markers = grid.ObjectMarkers.Select(marker => (LevelDocument.WalkGridBytes + indices[marker.Entity], marker)).ToArray();
        var sameMapping = previous is not null && ReferenceEquals(previous.Domain.SourceIdentity, sourceIdentity) &&
            previous.Domain.SourceGeneration == generation && ReferenceEquals(previous.Domain.CatalogIdentity, catalogIdentity) &&
            source.Objects.Select(entity => (entity.Offset, entity.ClassName))
                .SequenceEqual(previous._source.Objects.Select(entity => (entity.Offset, entity.ClassName)));
        Domain = sameMapping ? previous!.Domain : new InspectionDomain(sourceIdentity, generation,
            catalogIdentity, new object(), CellAndObjectGranularity, checked(LevelDocument.WalkGridBytes + source.Objects.Count));
        Objects = Array.AsReadOnly(source.Objects.Select((entity, index) => new Gen4ObjectRow(entity,
            new InspectionTarget(Domain, LevelDocument.WalkGridBytes + index))).ToArray());
        var units = Gen4WalkGridRenderer.WorldUnitsPerCell;
        var origin = units * Gen4WalkGridRenderer.WorldOriginCell;
        var coordinates = new MapCoordinateSpace(worldId, null, "grid cells", new Vector3(-origin, origin, 0),
            new Vector3(0, -units, 0), new Vector3(units, 0, 0));
        var bounds = new MapRectangle(0, 0, LevelDocument.WalkGridSide, LevelDocument.WalkGridSide);
        var raster = new MapRaster(new DecodedImage(grid.Image.Width, grid.Image.Height, grid.Image.Rgba), bounds);
        Document = new MapDocument(Domain, coordinates, bounds, [new MapLayer(GridLayerId, source.Name, [raster], [])]);
    }

    /// <summary>Gets the stable source/cell/object mapping, independent of the marker checkbox.</summary>
    public InspectionDomain Domain { get; }
    /// <summary>Gets the native map with the recovered world/grid axes and unchanged display pixels.</summary>
    internal MapDocument Document { get; }
    /// <summary>Gets every original object occurrence in source order, including objects without visible or valid positions.</summary>
    internal IReadOnlyList<Gen4ObjectRow> Objects { get; }

    /// <summary>Returns up to 63 displayed marker occurrences followed by the exact addressed raw cell.</summary>
    /// <remarks>Reverse marker drawing order determines priority. Further overlaps are omitted after 63 marker hits,
    /// reserving the final candidate for the raw cell within the shared map selection limit of 64.</remarks>
    /// <param name="context">Current map point, tolerance and visible layer identities.</param>
    /// <param name="cancellationToken">Cancellation observed before and during the marker scan.</param>
    /// <returns>At most 64 candidates in deterministic drawing order with the raw cell last;
    /// cell values are never inferred from painted marker pixels.</returns>
    public IReadOnlyList<InspectionResult> Query(MapInspectionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!context.VisibleLayers.Contains(GridLayerId) || !Contains(Document.Bounds, context.Point, 0)) return [];
        var results = new List<InspectionResult>(MaximumMarkerResults + 1);
        for (var index = _markers.Length - 1; index >= 0 && results.Count < MaximumMarkerResults; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (occurrence, marker) = _markers[index];
            if (Contains(MarkerBounds(marker), context.Point, context.Tolerance))
                results.Add(new InspectionResult(new InspectionTarget(Domain, occurrence), InspectionHitKind.MapMarker));
        }
        cancellationToken.ThrowIfCancellationRequested();
        var column = (int)Math.Floor(context.Point.X);
        var row = (int)Math.Floor(context.Point.Y);
        results.Add(new InspectionResult(new InspectionTarget(Domain, row * LevelDocument.WalkGridSide + column), InspectionHitKind.Bounds));
        return results.AsReadOnly();
    }

    /// <summary>Describes original cell bytes or an exact original object, preserving duplicate names and offsets.</summary>
    /// <remarks>Required identity and position properties are always retained. Additional authored properties retain
    /// source order up to the shared metadata limit; a final diagnostic reports any omitted entries without altering the source.</remarks>
    /// <param name="target">A target in this source mapping.</param>
    /// <returns>Raw source properties and selection bounds in stored column/row coordinates.</returns>
    /// <exception cref="ArgumentException">The target belongs to another source mapping.</exception>
    public MapInspectionDetails Describe(InspectionTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!ReferenceEquals(target.Domain, Domain)) throw new ArgumentException("The target belongs to another level.", nameof(target));
        if (target.OccurrenceIndex < LevelDocument.WalkGridBytes) return DescribeCell(target.OccurrenceIndex);
        var entity = _source.Objects[target.OccurrenceIndex - LevelDocument.WalkGridBytes];
        var marker = _markers.FirstOrDefault(item => item.Occurrence == target.OccurrenceIndex).Marker;
        var properties = new List<KeyValuePair<string, string>>
        {
            new("Class", entity.ClassName), new("Record", $"{entity.Code} @ 0x{entity.Offset:X}"),
            new("Object occurrence", (target.OccurrenceIndex - LevelDocument.WalkGridBytes).ToString(CultureInfo.InvariantCulture)),
            new("Position provenance", "authored initial position; scripts may move the object")
        };
        if (marker is not null)
        {
            properties.Add(new("World position", string.Create(CultureInfo.InvariantCulture, $"{marker.WorldPosition.X:G9}, {marker.WorldPosition.Y:G9}, {marker.WorldPosition.Z:G9}")));
            properties.Add(new("Stored cell", string.Create(CultureInfo.InvariantCulture, $"{marker.Cell.Column}, {marker.Cell.Row}")));
        }
        var available = MapLimits.MaximumProperties - properties.Count;
        var truncated = entity.Properties.Count > available;
        var included = Math.Min(entity.Properties.Count, available - (truncated ? 1 : 0));
        for (var index = 0; index < included; index++)
        {
            var property = entity.Properties[index];
            properties.Add(new(property.Key, property.Value));
        }
        if (truncated)
        {
            properties.Add(new("Metadata limit", string.Create(CultureInfo.InvariantCulture,
                $"{entity.Properties.Count - included} authored properties omitted from inspection; source data is unchanged.")));
        }
        return new MapInspectionDetails(entity.Name.Length == 0 ? $"object 0x{entity.Offset:X}" : entity.Name,
            properties.AsReadOnly(), marker is null ? null : MarkerBounds(marker));
    }

    /// <summary>Reads one stored byte and identifies its source-cell bounds and recovered world-space center.</summary>
    /// <param name="index">Validated row-major cell ordinal.</param>
    /// <returns>Explicit empty, known group, or unknown-value information without guessing collision behavior.</returns>
    private MapInspectionDetails DescribeCell(int index)
    {
        var column = index % LevelDocument.WalkGridSide;
        var row = index / LevelDocument.WalkGridSide;
        var value = _source.WalkGrid[index];
        var world = Gen4WalkGridRenderer.GridToWorld(new Vector2(column + 0.5f, row + 0.5f));
        var interpretation = value switch
        {
            0 => "empty",
            <= 4 => "collision group; scripts control activation",
            _ => "unknown stored value"
        };
        return new MapInspectionDetails(string.Create(CultureInfo.InvariantCulture, $"Cell ({column}, {row})"),
        [
            new("Column", column.ToString(CultureInfo.InvariantCulture)), new("Row", row.ToString(CultureInfo.InvariantCulture)),
            new("Stored index", index.ToString(CultureInfo.InvariantCulture)), new("Raw value", string.Create(CultureInfo.InvariantCulture, $"{value} (0x{value:X2})")),
            new("Interpretation", interpretation),
            new("World center (X, Y)", string.Create(CultureInfo.InvariantCulture, $"{world.X:G9}, {world.Y:G9}"))
        ], new MapRectangle(column, row, 1, 1));
    }

    /// <summary>Returns the actual clipped three-pixel marker footprint painted by the existing renderer.</summary>
    private static MapRectangle MarkerBounds(Gen4ObjectMarker marker)
    {
        var left = Math.Max(0, marker.Cell.Column - 1);
        var top = Math.Max(0, marker.Cell.Row - 1);
        return new MapRectangle(left, top, Math.Min(LevelDocument.WalkGridSide, marker.Cell.Column + 2) - left,
            Math.Min(LevelDocument.WalkGridSide, marker.Cell.Row + 2) - top);
    }

    /// <summary>Tests a half-open source footprint with the caller's explicit map-space tolerance.</summary>
    private static bool Contains(MapRectangle bounds, MapPoint point, double tolerance) =>
        point.X >= bounds.X - tolerance && point.Y >= bounds.Y - tolerance &&
        point.X < bounds.X + bounds.Width + tolerance && point.Y < bounds.Y + bounds.Height + tolerance;
}
