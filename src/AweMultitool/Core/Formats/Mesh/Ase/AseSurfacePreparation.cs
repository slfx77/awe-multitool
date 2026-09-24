using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Shares the existing ASE preview's boundary, donor-surface, face-visibility and rest-normal rules.</summary>
/// <remarks>Welding mutates every supplied position frame. Callers preserving source state must first copy those
/// arrays. Donor selection, welding and topology admission remain separate so callers can retain their decisions
/// and preserve the established order: filter the clip object, weld it, pair its donor, then compare areas.</remarks>
internal static class AseSurfacePreparation
{
    /// <summary>Moves nearby open-boundary vertices to each cluster's mean in every animation frame.</summary>
    /// <param name="obj">A mesh-bearing object whose position arrays the caller permits this method to mutate.</param>
    /// <param name="maximumComparisons">Maximum squared boundary candidate count; legacy callers retain an unrestricted default.</param>
    /// <param name="cancellationToken">Cancels before mutation and during boundary discovery, clustering and frame averaging.</param>
    /// <returns>Owned cluster membership used in every pose, for derived-appearance provenance.</returns>
    /// <remarks>Clusters use the first frame's existing enumeration order and 1.5% of its radius. The same
    /// point identities are averaged in every frame; indices, normals, UVs and the donor remain unchanged.
    /// Callers must supply consistent point domains across frames, as the existing preview requires.</remarks>
    internal static IReadOnlyList<IReadOnlyList<int>> WeldOpenBoundaries(AseGeometryObject obj,
        long maximumComparisons = long.MaxValue, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rest = obj.Frames[0];
        var open = OpenBoundaryVertices(rest, cancellationToken);
        if (open.Count < 2)
        {
            return [];
        }
        if ((long)open.Count * open.Count > maximumComparisons)
            throw new NotSupportedException("ASE boundary welding exceeds its comparison budget.");
        var tolerance = 0.015f * ObjectRadius(rest, cancellationToken);
        var clusters = ClusterByDistance(open, rest.Vertices, tolerance, cancellationToken);
        foreach (var cluster in clusters)
        {
            foreach (var vertices in obj.Frames.Select(static frame => frame.Vertices))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var centre = Vector3.Zero;
                foreach (var vertex in cluster)
                {
                    centre += vertices[vertex];
                }

                centre /= cluster.Count;
                foreach (var vertex in cluster)
                {
                    vertices[vertex] = centre;
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return clusters.Select(cluster => (IReadOnlyList<int>)cluster.AsReadOnly()).ToArray();
    }

    /// <summary>Collects vertices on edges used by exactly one face, preserving the existing encounter order.</summary>
    /// <param name="frame">The rest snapshot supplying triangle point identities.</param>
    /// <returns>Distinct boundary point indices; coincident positions do not merge their identities.</returns>
    private static List<int> OpenBoundaryVertices(AseMeshFrame frame, CancellationToken cancellationToken)
    {
        var uses = new Dictionary<(int, int), int>();
        foreach (var face in frame.Faces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var (a, b) in (ReadOnlySpan<(int, int)>)
                     [(face.A, face.B), (face.B, face.C), (face.C, face.A)])
            {
                var key = a < b ? (a, b) : (b, a);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        }

        var open = new HashSet<int>();
        foreach (var ((a, b), count) in uses)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count == 1)
            {
                open.Add(a);
                open.Add(b);
            }
        }

        return [.. open];
    }

    /// <summary>Measures the maximum point distance from the single-precision arithmetic mean.</summary>
    /// <param name="frame">The original rest positions before welding.</param>
    /// <returns>The existing preview radius, or zero for an empty point table.</returns>
    private static float ObjectRadius(AseMeshFrame frame, CancellationToken cancellationToken)
    {
        var centre = Vector3.Zero;
        foreach (var vertex in frame.Vertices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            centre += vertex;
        }

        centre /= Math.Max(frame.Vertices.Length, 1);

        var radius = 0f;
        foreach (var vertex in frame.Vertices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            radius = MathF.Max(radius, Vector3.Distance(vertex, centre));
        }

        return radius;
    }

    /// <summary>Greedily groups unused boundary points within the tolerance of each encountered seed.</summary>
    /// <param name="candidates">Distinct boundary point indices in their existing encounter order.</param>
    /// <param name="positions">The unchanged rest positions used for every comparison.</param>
    /// <param name="tolerance">The inclusive seed distance; this is not a transitive distance closure.</param>
    /// <returns>Clusters containing at least two points, with the established seed and member order.</returns>
    private static List<List<int>> ClusterByDistance(List<int> candidates, Vector3[] positions, float tolerance,
        CancellationToken cancellationToken)
    {
        var clusters = new List<List<int>>();
        var used = new HashSet<int>();
        foreach (var seed in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!used.Add(seed))
            {
                continue;
            }

            var cluster = new List<int> { seed };
            foreach (var other in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (used.Contains(other) || !(Vector3.Distance(positions[seed], positions[other]) <= tolerance)) continue;
                used.Add(other);
                cluster.Add(other);
            }

            if (cluster.Count > 1)
            {
                clusters.Add(cluster);
            }
        }

        return clusters;
    }

    /// <summary>Recognizes the existing Biped helper-name filter without treating all mesh-bearing objects as visible.</summary>
    /// <param name="name">The original object name.</param>
    /// <returns>True for the case-insensitive Bip01 and biphair prefixes.</returns>
    internal static bool IsRigNode(string name)
    {
        return name.StartsWith("Bip01", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("biphair", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Pairs an untextured clip object with the existing ordinal donor candidate when base point and face counts match.</summary>
    /// <param name="donor">The selected parsed donor, or null when no candidate was selected.</param>
    /// <param name="obj">The clip object, with at least one frame.</param>
    /// <param name="index">The caller's ordinal among processed clip objects.</param>
    /// <returns>The borrowed donor scene and object, or null; neither is copied or changed.</returns>
    /// <remarks>The legacy caller increments this ordinal after filtering clip rig objects, but this method
    /// includes every mesh-bearing donor object. That established discrepancy is deliberately preserved.
    /// Matching counts does not prove vertex correspondence or a complete donor UV domain.</remarks>
    internal static (AseScene Scene, AseGeometryObject Object)? FindSurface(
        AseScene? donor, AseGeometryObject obj, int index)
    {
        if (donor is null || obj.Frames[0].TexCoords.Length > 0)
        {
            return null;
        }

        var candidates = donor.Objects.Where(static o => o.Frames.Count > 0).ToArray();
        if ((uint)index >= (uint)candidates.Length)
        {
            return null;
        }

        var candidate = candidates[index];
        var theirs = candidate.Frames[0];
        var ours = obj.Frames[0];

        return theirs.Vertices.Length == ours.Vertices.Length && theirs.Faces.Length == ours.Faces.Length
            ? (donor, candidate)
            : null;
    }

    /// <summary>Compares donor and original triangle areas on the clip's current rest positions.</summary>
    /// <param name="clip">The clip rest frame after any boundary welding.</param>
    /// <param name="donor">The paired donor rest frame, whose positions are not used in the comparison.</param>
    /// <returns>True when both face lists have positive area and their ratio is strictly between 0.98 and 1.02.</returns>
    /// <remarks>This is the existing preview heuristic. It rejects zero-face snapshots and the stretched
    /// donor topology encountered in commandershrink; it does not prove correspondence for arbitrary meshes.</remarks>
    internal static bool CanAdoptTopology(AseMeshFrame clip, AseMeshFrame donor)
    {
        if (donor.Faces.Length == 0 || clip.Faces.Length == 0)
        {
            return false;
        }

        var own = TriangleArea(clip, clip.Faces);
        var borrowed = TriangleArea(clip, donor.Faces);
        if (own <= 0f || borrowed <= 0f)
        {
            return false;
        }

        var ratio = borrowed / own;
        return ratio is > 0.98f and < 1.02f;
    }

    /// <summary>Sums triangle areas using the current clip points and the existing single-precision arithmetic.</summary>
    /// <param name="frame">The point domain on which to measure faces.</param>
    /// <param name="faces">The original or donor triangles, in their declared order.</param>
    /// <returns>Total area, or zero if any face references an unavailable point.</returns>
    private static float TriangleArea(AseMeshFrame frame, AseFace[] faces)
    {
        var total = 0f;
        foreach (var face in faces)
        {
            if ((uint)face.A >= (uint)frame.Vertices.Length ||
                (uint)face.B >= (uint)frame.Vertices.Length ||
                (uint)face.C >= (uint)frame.Vertices.Length)
            {
                return 0f;
            }

            var a = frame.Vertices[face.A];
            total += Vector3.Cross(frame.Vertices[face.B] - a, frame.Vertices[face.C] - a).Length();
        }

        return total * 0.5f;
    }

    /// <summary>Applies the existing surface heuristic for meshes whose two sides are authored as overlapping faces.</summary>
    /// <param name="frame">The selected surface rest frame, even when its topology will not be adopted.</param>
    /// <returns>True for repeated point triples or sufficient oppositely wound coplanar neighbors.</returns>
    /// <remarks>The repeated-triple branch ignores winding, matching the existing implementation. Callers
    /// negate this result to select double-sided drawing; no source face is removed.</remarks>
    internal static bool HasReversedDuplicateFaces(AseMeshFrame frame)
    {
        var seen = new HashSet<(int, int, int)>();
        foreach (var face in frame.Faces)
        {
            Span<int> corners = [face.A, face.B, face.C];
            corners.Sort();
            if (!seen.Add((corners[0], corners[1], corners[2])))
            {
                return true;
            }
        }

        return HasOpposedCoplanarNeighbours(frame);
    }

    /// <summary>Counts oppositely traversed edges whose face normals oppose within the established dot threshold.</summary>
    /// <param name="frame">The selected surface point and face domains.</param>
    /// <returns>True for at least three opposed edges and a count at least one tenth of the face count.</returns>
    private static bool HasOpposedCoplanarNeighbours(AseMeshFrame frame)
    {
        var edges = new Dictionary<(int, int), Vector3>();
        var opposed = 0;
        foreach (var face in frame.Faces)
        {
            if (FaceNormal(frame, face) is not { } normal)
            {
                continue;
            }

            foreach (var (a, b) in (ReadOnlySpan<(int, int)>)
                     [(face.A, face.B), (face.B, face.C), (face.C, face.A)])
            {
                if (edges.TryGetValue((b, a), out var opposite) &&
                    Vector3.Dot(opposite, normal) < -0.999f)
                {
                    opposed++;
                }

                edges[(a, b)] = normal;
            }
        }

        return opposed >= 3 && opposed * 10 >= frame.Faces.Length;
    }

    /// <summary>Selects the computed rest-face normal or the original face-ordinal corner normal under an explicit output basis.</summary>
    /// <param name="rest">The clip rest frame containing original corner normals.</param>
    /// <param name="geometricNormal">A computed rest normal when donor topology was adopted, otherwise null.</param>
    /// <param name="faceIndex">The selected face ordinal used by the existing corner-normal fallback.</param>
    /// <param name="corner">The corner ordinal from zero through two.</param>
    /// <param name="convert">Converts a selected source direction into the caller's output basis.</param>
    /// <param name="fallback">The caller's existing output direction for absent or nearly zero stored normals.</param>
    /// <returns>The converted direction without final normalization, or the exact fallback vector.</returns>
    /// <remarks>The length check follows conversion, preserving the legacy arithmetic order. Computed
    /// normals bypass that fallback test; callers normalize the returned direction when emitting vertices.</remarks>
    internal static Vector3 CornerNormal(AseMeshFrame rest, Vector3? geometricNormal, int faceIndex, int corner,
        Func<Vector3, Vector3> convert, Vector3 fallback)
    {
        if (geometricNormal is { } computed)
        {
            return convert(computed);
        }

        var normalIndex = faceIndex * 3 + corner;
        if ((uint)normalIndex >= (uint)rest.CornerNormals.Length)
        {
            return fallback;
        }

        var stored = convert(rest.CornerNormals[normalIndex]);

        return stored.LengthSquared() < 1e-12f ? fallback : stored;
    }

    /// <summary>Computes a face direction from the current rest positions without reading authored normals.</summary>
    /// <param name="frame">The point domain on which to evaluate the triangle.</param>
    /// <param name="face">The original or adopted triangle point identities.</param>
    /// <returns>A normalized direction, or null for an unavailable point or cross-product length at most 1e-12.</returns>
    internal static Vector3? FaceNormal(AseMeshFrame frame, AseFace face)
    {
        if ((uint)face.A >= (uint)frame.Vertices.Length ||
            (uint)face.B >= (uint)frame.Vertices.Length ||
            (uint)face.C >= (uint)frame.Vertices.Length)
        {
            return null;
        }

        var cross = Vector3.Cross(
            frame.Vertices[face.B] - frame.Vertices[face.A],
            frame.Vertices[face.C] - frame.Vertices[face.A]);
        var length = cross.Length();

        return length > 1e-12f ? cross / length : null;
    }
}
