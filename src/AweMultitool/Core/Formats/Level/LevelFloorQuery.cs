using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Queries the raw OMT floor independently of rendered geometry, materials and scene representation.</summary>
/// <remarks>The caller retains the source until the first query finishes. Completed triangle data owns its positions
/// and can be queried after source retirement. Use one instance sequentially per assembly; cancellation is never cached.</remarks>
internal sealed class LevelFloorQuery
{
    /// <summary>The default triangle ceiling, bounding List capacity to 144 MiB of numeric payload.</summary>
    /// <remarks>A capacity increase temporarily retains the previous array, so growth uses at most 216 MiB of numeric
    /// payload. These limits exclude the borrowed source, the currently parsed shape and managed collection headers.</remarks>
    internal const int DefaultMaximumTriangles = 4 * 1024 * 1024;

    private readonly OmSceneSource _source;
    private readonly CancellationToken _cancellationToken;
    private readonly int _maximumTriangles;
    private List<(Vector3 A, Vector3 B, Vector3 C)>? _triangles;

    /// <summary>Retains only the borrowed source and query policy, deferring leaf reads until a floor is requested.</summary>
    /// <param name="source">The source directory and handle retained by the assembly owner.</param>
    /// <param name="cancellationToken">Cancels preparation and subsequent cached scans.</param>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    internal LevelFloorQuery(OmSceneSource source, CancellationToken cancellationToken = default)
        : this(source, DefaultMaximumTriangles, cancellationToken)
    {
    }

    /// <summary>Retains a caller-selected bounded triangle ceiling without opening a leaf or owning its source.</summary>
    /// <param name="source">The source retained through initial floor preparation.</param>
    /// <param name="maximumTriangles">A positive ceiling up to the default four Mi triangles; exceeding it fails explicitly.</param>
    /// <param name="cancellationToken">Cancels preparation and later cached queries.</param>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The triangle ceiling is outside its bounded range.</exception>
    internal LevelFloorQuery(OmSceneSource source, int maximumTriangles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maximumTriangles is < 1 or > DefaultMaximumTriangles)
            throw new ArgumentOutOfRangeException(nameof(maximumTriangles));
        _source = source;
        _cancellationToken = cancellationToken;
        _maximumTriangles = maximumTriangles;
    }

    /// <summary>Finds the highest containing triangle no more than one engine unit above the entity's origin.</summary>
    /// <param name="position">The original engine-space position, with no presentation Z reflection.</param>
    /// <returns>The existing barycentric floor height, or null over a void or vertically degenerate triangles.</returns>
    /// <exception cref="NotSupportedException">Preparing raw floor geometry exceeds the triangle ceiling.</exception>
    /// <exception cref="OperationCanceledException">The source or assembly lifetime was canceled.</exception>
    /// <remarks>Collision volumes and dangling or absent materials remain eligible. Height tolerances, inclusive
    /// edges and Float32 arithmetic match existing placement; this does not implement native viewport collision.</remarks>
    internal float? FindFloorBelow(Vector3 position)
    {
        CheckCancellation();
        var triangles = _triangles ?? Prepare();
        float? best = null;
        for (var index = 0; index < triangles.Count; index++)
        {
            if ((index & 1023) == 0) CheckCancellation();
            var (a, b, c) = triangles[index];
            var den = (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
            if (MathF.Abs(den) < 1e-9f) continue;
            var px = position.X - a.X;
            var pz = position.Z - a.Z;
            var u = (px * (c.Z - a.Z) - pz * (c.X - a.X)) / den;
            var v = ((b.X - a.X) * pz - (b.Z - a.Z) * px) / den;
            if (u < 0f || v < 0f || u + v > 1f) continue;
            var y = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
            if (y <= position.Y + 1f && (best is null || y > best)) best = y;
        }
        CheckCancellation();
        return best;
    }

    /// <summary>Reads each original shape once and publishes complete or historically permitted partial floor data.</summary>
    /// <returns>The owned triangle list, also retained for later queries.</returns>
    /// <exception cref="NotSupportedException">The bounded triangle cache cannot hold the source floor.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents cache publication, including after a read failure.</exception>
    /// <remarks>As in existing assembly, an I/O or malformed-shape failure stops the scan and retains earlier valid
    /// triangles. Failure before any valid shape leaves an empty floor. It never fabricates a replacement surface.</remarks>
    private List<(Vector3 A, Vector3 B, Vector3 C)> Prepare()
    {
        var triangles = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken, _source.SourceCancellationToken);
        var token = linked.Token;
        try
        {
            foreach (var entry in _source.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.Directory != OmtFile.ShapeType) continue;
                using var payload = _source.OpenRead(entry, token);
                var shape = OmShapeFile.Parse(payload, entry.Name, token);
                Append(shape, triangles, token);
            }
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            // A later unreadable shape preserves earlier valid floor triangles, matching existing placement.
        }
        CheckCancellation();
        _triangles = triangles;
        return triangles;
    }

    /// <summary>Copies the original polygon fan's positions without filtering by material or rendered visibility.</summary>
    /// <param name="shape">The current parsed raw shape.</param>
    /// <param name="triangles">The private, not-yet-published floor cache.</param>
    /// <param name="token">The combined source and assembly lifetime.</param>
    /// <exception cref="NotSupportedException">Adding a triangle would exceed the caller's memory ceiling.</exception>
    private void Append(OmShape shape, List<(Vector3 A, Vector3 B, Vector3 C)> triangles, CancellationToken token)
    {
        foreach (var polygon in shape.Polygons)
        {
            token.ThrowIfCancellationRequested();
            var corners = polygon.Vertices;
            for (var index = 1; index + 1 < corners.Length; index++)
            {
                if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
                if (triangles.Count == _maximumTriangles)
                    throw new NotSupportedException("The raw OMT floor exceeds its bounded triangle cache.");
                triangles.Add((shape.Vertices[corners[0].VertexIndex], shape.Vertices[corners[index].VertexIndex],
                    shape.Vertices[corners[index + 1].VertexIndex]));
            }
        }
    }

    /// <summary>Observes both lifetimes even when a query uses only cached positions and opens no input cursor.</summary>
    /// <exception cref="OperationCanceledException">The assembly or its original source has been canceled.</exception>
    private void CheckCancellation()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _source.SourceCancellationToken.ThrowIfCancellationRequested();
    }
}
