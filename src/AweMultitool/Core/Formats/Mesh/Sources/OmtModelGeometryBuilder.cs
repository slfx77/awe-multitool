// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Copies strict revision-two OMT geometry into Shared without mirroring, welding or regrouping polygons.</summary>
public static class OmtModelGeometryBuilder
{
    /// <summary>Bounds expanded geometry, retained native data and their temporary construction buffers.</summary>
    public const long MaximumGeometryBytes = 512L * 1024 * 1024;
    /// <summary>Bounds native-state row overhead while retaining one primitive per original polygon.</summary>
    public const int MaximumPolygons = 32_768;
    /// <summary>Bounds aggregate convexity work before allocating output geometry.</summary>
    public const long MaximumConvexityComparisons = 64L * 1024 * 1024;

    /// <summary>Preserves exact source domains and supplies explicitly checked reader triangulation.</summary>
    /// <param name="shape">Borrowed strict ParseSource output; source arrays are never changed or retained.</param>
    /// <param name="materialIndices">One resolved document material index per polygon; null explicitly means NoDraw.</param>
    /// <param name="cancellationToken">Cancels validation and conversion before publishing a partial result.</param>
    /// <returns>Owned source-coordinate geometry and mesh-zero native state, or node-zero native state for an empty shape.</returns>
    /// <exception cref="InvalidDataException">Source domains or numeric geometry are inconsistent.</exception>
    /// <exception cref="NotSupportedException">Source metadata is absent, a polygon cannot safely use the documented convex fan, or a budget is exceeded.</exception>
    public static OmtModelGeometryResult Build(OmShape shape, IReadOnlyList<int?> materialIndices,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(materialIndices);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateBudget(shape, materialIndices, cancellationToken);
        var source = shape.Source!;
        var native = new List<SceneNativeState>(shape.Polygons.Length + 3);
        var diagnostics = new List<SceneDiagnostic>();
        AddShapeState(shape, native, cancellationToken);
        if (shape.Polygons.Length == 0)
        {
            native.Add(new(new(SceneElementKind.Node, 0), "awt.omt.point-table", 1,
                new JsonObject { ["count"] = shape.Vertices.Length, ["encoding"] = "float32-le XYZ" }.ToJsonString(),
                rawBytes: Encode(shape.Vertices, cancellationToken)));
            cancellationToken.ThrowIfCancellationRequested();
            return new(null, native, diagnostics);
        }
        var pointBytes = Encode(shape.Vertices, cancellationToken);
        var points = new SceneAttributeStream("omt.points", "omt.source-position", SceneAttributeDomain.Point,
            SceneAttributeComponentType.Float32, 3, shape.Vertices.Length, pointBytes);
        var primitives = new ScenePrimitive[shape.Polygons.Length];
        for (var polygonIndex = 0; polygonIndex < shape.Polygons.Length; polygonIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var polygon = shape.Polygons[polygonIndex];
            CheckConvexPolygon(shape, polygon, polygonIndex, cancellationToken);
            primitives[polygonIndex] = BuildPolygon(shape, polygon, polygonIndex, materialIndices[polygonIndex],
                points, native, diagnostics, cancellationToken);
        }
        if (source.NormalSummary.RequiresInterpretation)
            diagnostics.Add(new("awt.omt.authored-normal-values", DocumentText.Raw(
                "OMT contains zero or nonfinite authored normals. Their original float32 bits remain in native state; affected corner shading uses explicitly derived flat normals.")));
        var flatCount = primitives.Count(primitive => primitive.NormalMode == SceneNormalMode.Flat);
        if (flatCount > 128)
            diagnostics.Add(new("awt.omt.derived-flat-summary", DocumentText.Raw(
                $"OMT uses DerivedFlat shading for {flatCount} polygons. Individual warnings are limited to 128; every polygon's normal policy remains in native metadata.")));
        cancellationToken.ThrowIfCancellationRequested();
        return new(new SceneMesh(shape.Name, primitives), native, diagnostics);
    }

    /// <summary>Checks aggregate allocation and work limits before expanding any source corner.</summary>
    private static void ValidateBudget(OmShape shape, IReadOnlyList<int?> materials, CancellationToken token)
    {
        if (shape.Version != 2 || shape.Source is null)
            throw new NotSupportedException("OMT geometry requires complete revision-two ParseSource metadata.");
        if (materials.Count != shape.Polygons.Length || materials.Any(index => index < 0))
            throw new InvalidDataException("OMT requires one nonnegative or null material index per original polygon.");
        if (shape.Polygons.Length > MaximumPolygons || shape.Normals.LongLength * 12 > SceneNativeState.MaximumRawBytes ||
            shape.Vertices.LongLength * 12 > SceneNativeState.MaximumRawBytes ||
            (long)shape.Source.BoundingSpheres.Count * 16 > SceneNativeState.MaximumRawBytes)
            throw new NotSupportedException("OMT source domains exceed the geometry adapter's retained-state budget.");
        long bytes = shape.Vertices.LongLength * 24 + shape.Normals.LongLength * 24 +
            (long)shape.Source.BoundingSpheres.Count * 32 + shape.Polygons.LongLength * 4096;
        long comparisons = 0;
        foreach (var polygon in shape.Polygons)
        {
            token.ThrowIfCancellationRequested();
            if (polygon.Source is null)
                throw new NotSupportedException("OMT polygons require complete revision-two ParseSource metadata.");
            var corners = polygon.Vertices.Length;
            if (corners < 3) throw new InvalidDataException("An OMT source polygon requires at least three corners.");
            bytes += (long)corners * 256;
            comparisons += (long)corners * corners;
            if (bytes > MaximumGeometryBytes || comparisons > MaximumConvexityComparisons)
                throw new NotSupportedException("OMT expanded geometry or convexity work exceeds the explicit adapter budget.");
        }
        foreach (var point in shape.Vertices)
        {
            token.ThrowIfCancellationRequested();
            if (!IsFinite(point)) throw new InvalidDataException("An OMT source position is nonfinite.");
        }
        foreach (var corner in shape.Polygons.SelectMany(polygon => polygon.Vertices))
        {
            token.ThrowIfCancellationRequested();
            if ((uint)corner.VertexIndex >= (uint)shape.Vertices.Length ||
                (uint)corner.NormalIndex >= (uint)shape.Normals.Length ||
                !float.IsFinite(corner.U) || !float.IsFinite(corner.V))
                throw new InvalidDataException("An OMT source corner has an invalid point, normal or UV domain.");
        }
    }

    /// <summary>Retains corner identities and raw UVs while providing the established portable V interpretation.</summary>
    private static ScenePrimitive BuildPolygon(OmShape shape, OmPolygon polygon, int polygonIndex,
        int? materialIndex, SceneAttributeStream points, List<SceneNativeState> native,
        List<SceneDiagnostic> diagnostics, CancellationToken token)
    {
        var count = polygon.Vertices.Length;
        var vertices = new SceneVertex[count];
        var pointIndices = new int[count];
        var corners = new int[count];
        var normalIndices = new byte[count * 4];
        var uvBytes = new byte[count * 8];
        var invalidNormals = 0;
        for (var index = 0; index < count; index++)
        {
            token.ThrowIfCancellationRequested();
            var corner = polygon.Vertices[index];
            var normal = shape.Normals[corner.NormalIndex];
            if (!IsFinite(normal) || normal == Vector3.Zero)
            {
                invalidNormals++;
                normal = Vector3.Zero; // Ignored by Flat mode; original bits remain in the mesh's normal table.
            }
            vertices[index] = new(shape.Vertices[corner.VertexIndex], normal, Vector4.One,
                new(corner.U, 1f + corner.V));
            pointIndices[index] = corner.VertexIndex;
            corners[index] = index;
            BinaryPrimitives.WriteInt32LittleEndian(normalIndices.AsSpan(index * 4), corner.NormalIndex);
            BinaryPrimitives.WriteSingleLittleEndian(uvBytes.AsSpan(index * 8), corner.U);
            BinaryPrimitives.WriteSingleLittleEndian(uvBytes.AsSpan(index * 8 + 4), corner.V);
        }
        var triangles = new int[(count - 2) * 3];
        for (var index = 0; index < count - 2; index++)
        {
            token.ThrowIfCancellationRequested();
            triangles[index * 3] = 0;
            triangles[index * 3 + 1] = index + 1;
            triangles[index * 3 + 2] = index + 2;
        }
        var flat = invalidNormals != 0;
        AddPolygonState(polygon, polygonIndex, flat, native);
        if (flat && diagnostics.Count < 128)
            diagnostics.Add(new("awt.omt.derived-flat-normals", DocumentText.Raw(
                $"OMT polygon {polygonIndex} has {invalidNormals} unusable indexed normals. This polygon uses DerivedFlat shading; all original directions and references remain retained.")));
        return new ScenePrimitive($"polygon-{polygonIndex}", vertices, triangles, materialIndex,
            normalMode: flat ? SceneNormalMode.Flat : SceneNormalMode.Vertex)
        {
            Purpose = materialIndex is null ? ScenePrimitivePurpose.NoDraw : ScenePrimitivePurpose.Render,
            Faces = new SceneFaceList([count], corners),
            PointIndices = new ScenePointIndices(shape.Vertices.Length, pointIndices),
            NormalProvenance = new(flat ? SceneNormalProvenanceKind.Flat : SceneNormalProvenanceKind.Authored),
            Attributes = PolygonAttributes(polygonIndex, count, points, normalIndices, uvBytes)
        };
    }

    /// <summary>Attaches the complete point pool once, preventing repeated full-table validation for every polygon.</summary>
    private static SceneAttributeStream[] PolygonAttributes(int polygonIndex, int count, SceneAttributeStream points,
        byte[] normalIndices, byte[] uvBytes)
    {
        var references = new SceneAttributeStream("omt.normal-indices", "omt.source-normal-index", SceneAttributeDomain.FaceCorner,
            SceneAttributeComponentType.Int32, 1, count, normalIndices);
        var uv = new SceneAttributeStream("omt.uv", "omt.source-uv", SceneAttributeDomain.FaceCorner,
            SceneAttributeComponentType.Float32, 2, count, uvBytes);
        return polygonIndex == 0 ? [points, references, uv] : [references, uv];
    }

    /// <summary>Admits only simple planar convex polygons before emitting the engine's ordered fan.</summary>
    /// <remarks>Every projected edge must bound every other point on the same side. This rejects concave
    /// and crossed polygons rather than silently applying the legacy unconditional fan. Work is bounded before entry.</remarks>
    private static void CheckConvexPolygon(OmShape shape, OmPolygon polygon, int ordinal, CancellationToken token)
    {
        var origin = shape.Vertices[polygon.Vertices[0].VertexIndex];
        double nx = 0, ny = 0, nz = 0, extent = 0;
        for (var index = 0; index < polygon.Vertices.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var a = shape.Vertices[polygon.Vertices[index].VertexIndex];
            var b = shape.Vertices[polygon.Vertices[(index + 1) % polygon.Vertices.Length].VertexIndex];
            double ax = (double)a.X - origin.X, ay = (double)a.Y - origin.Y, az = (double)a.Z - origin.Z;
            double bx = (double)b.X - origin.X, by = (double)b.Y - origin.Y, bz = (double)b.Z - origin.Z;
            nx += ay * bz - az * by;
            ny += az * bx - ax * bz;
            nz += ax * by - ay * bx;
            extent = Math.Max(extent, Math.Max(Math.Abs(ax), Math.Max(Math.Abs(ay), Math.Abs(az))));
        }
        var length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (length == 0)
            throw new NotSupportedException($"OMT polygon {ordinal} has no stable plane for reader triangulation.");
        nx /= length;
        ny /= length;
        nz /= length;
        int droppedAxis;
        if (Math.Abs(nx) >= Math.Abs(ny) && Math.Abs(nx) >= Math.Abs(nz)) droppedAxis = 0;
        else if (Math.Abs(ny) >= Math.Abs(nz)) droppedAxis = 1;
        else droppedAxis = 2;
        var orientation = Math.Sign(droppedAxis switch { 0 => nx, 1 => ny, _ => nz });
        var tolerance = extent * extent * 1e-10;
        foreach (var corner in polygon.Vertices)
        {
            token.ThrowIfCancellationRequested();
            var point = shape.Vertices[corner.VertexIndex];
            var distance = ((double)point.X - origin.X) * nx + ((double)point.Y - origin.Y) * ny +
                ((double)point.Z - origin.Z) * nz;
            if (Math.Abs(distance) > extent * 1e-5)
                throw new NotSupportedException($"OMT polygon {ordinal} is nonplanar; the source polygon is not replaced by an assumed fan.");
        }
        for (var index = 0; index < polygon.Vertices.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var a = shape.Vertices[polygon.Vertices[index].VertexIndex];
            var b = shape.Vertices[polygon.Vertices[(index + 1) % polygon.Vertices.Length].VertexIndex];
            foreach (var corner in polygon.Vertices)
            {
                token.ThrowIfCancellationRequested();
                var p = shape.Vertices[corner.VertexIndex];
                double ax = (double)b.X - a.X, ay = (double)b.Y - a.Y, az = (double)b.Z - a.Z;
                double px = (double)p.X - a.X, py = (double)p.Y - a.Y, pz = (double)p.Z - a.Z;
                var cross = droppedAxis switch
                {
                    0 => ay * pz - az * py,
                    1 => az * px - ax * pz,
                    _ => ax * py - ay * px
                };
                if (cross * orientation < -tolerance)
                    throw new NotSupportedException($"OMT polygon {ordinal} is concave or self-intersecting; reader triangulation is unsupported.");
            }
        }
    }

    /// <summary>Retains spheres, far-clip policy and the complete indexed normal table, including unused values.</summary>
    private static void AddShapeState(OmShape shape, List<SceneNativeState> native, CancellationToken token)
    {
        var source = shape.Source!;
        var target = new SceneElementRef(shape.Polygons.Length == 0 ? SceneElementKind.Node : SceneElementKind.Mesh, 0);
        native.Add(new(target, "awt.omt.shape", 1, new JsonObject
        {
            ["revision"] = shape.Version,
            ["bytesConsumed"] = shape.BytesConsumed,
            ["visualSphereBits"] = Bits(shape.VisualSphere),
            ["globalSphereBits"] = Bits(source.GlobalBoundingSphere),
            ["customFarZClipBits"] = BitConverter.SingleToInt32Bits(source.CustomFarZClip),
            ["customFarZClipFlag"] = source.CustomFarZClipFlag,
            ["pointCount"] = shape.Vertices.Length,
            ["normalCount"] = shape.Normals.Length,
            ["pointTablePrimitiveIndex"] = shape.Polygons.Length == 0 ? null : JsonValue.Create(0),
            ["polygonCount"] = shape.Polygons.Length,
            ["boundingSphereCount"] = source.BoundingSpheres.Count,
            ["nonFiniteNormals"] = source.NormalSummary.NonFiniteNormals,
            ["zeroNormals"] = source.NormalSummary.ZeroNormals,
            ["nonFinitePolygonNormals"] = source.NormalSummary.NonFinitePolygonNormals,
            ["zeroPolygonNormals"] = source.NormalSummary.ZeroPolygonNormals,
            ["basis"] = "Unchanged left-handed source coordinates, +Y up, +Z forward.",
            ["frontWinding"] = "Clockwise",
            ["triangulation"] = "Reader-derived ordered fan after planar convex admission; original n-gon corners remain in Faces.",
            ["uvInterpretation"] = "Portable UV0=(u,1+vStored); exact source (u,vStored) is a face-corner attribute."
        }.ToJsonString()));
        native.Add(new(target, "awt.omt.normal-table", 1,
            new JsonObject { ["count"] = shape.Normals.Length, ["encoding"] = "float32-le XYZ; exact authored bits, including nonfinite and zero values" }.ToJsonString(),
            rawBytes: Encode(shape.Normals, token)));
        var sphereBytes = new byte[source.BoundingSpheres.Count * 16];
        for (var index = 0; index < source.BoundingSpheres.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var sphere = source.BoundingSpheres[index];
            var bytes = sphereBytes.AsSpan(index * 16);
            BinaryPrimitives.WriteSingleLittleEndian(bytes, sphere.X);
            BinaryPrimitives.WriteSingleLittleEndian(bytes[4..], sphere.Y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes[8..], sphere.Z);
            BinaryPrimitives.WriteSingleLittleEndian(bytes[12..], sphere.W);
        }
        native.Add(new(target, "awt.omt.bounding-spheres", 1,
            new JsonObject { ["count"] = source.BoundingSpheres.Count, ["encoding"] = "float32-le XYZR" }.ToJsonString(), rawBytes: sphereBytes));
    }

    /// <summary>Preserves noncanonical flags and all sorting/material fields without interpreting float payload bits.</summary>
    private static void AddPolygonState(OmPolygon polygon, int index, bool flat, List<SceneNativeState> native)
    {
        var source = polygon.Source!;
        var link = source.MaterialLink;
        native.Add(new(new(SceneElementKind.Primitive, 0, index), "awt.omt.polygon", 1, new JsonObject
        {
            ["polygonIndex"] = index,
            ["cornerCount"] = polygon.Vertices.Length,
            ["normalBits"] = new JsonArray(BitConverter.SingleToInt32Bits(polygon.Normal.X),
                BitConverter.SingleToInt32Bits(polygon.Normal.Y), BitConverter.SingleToInt32Bits(polygon.Normal.Z)),
            ["twoSidedFlag"] = source.TwoSidedFlag,
            ["selectedFlag"] = source.SelectedFlag,
            ["priorityKey"] = source.PriorityKey,
            ["userId"] = source.UserId,
            ["correctSortingBits"] = BitConverter.SingleToInt32Bits(source.CorrectSorting),
            ["backCorrectSortingBits"] = BitConverter.SingleToInt32Bits(source.BackCorrectSorting),
            ["sortReferencePoint"] = source.SortReferencePoint,
            ["loadMaterialFlag"] = source.LoadMaterialFlag,
            ["materialLink"] = link is null ? null : new JsonObject
            {
                ["filledFlag"] = link.FilledFlag,
                ["chunkTypeCode"] = link.ChunkTypeCode,
                ["chunkId"] = link.ChunkId
            },
            ["normalPolicy"] = flat ? "DerivedFlat" : "AuthoredIndexed",
            ["normalPolicyEvidence"] = flat ? "At least one indexed corner direction is zero or nonfinite; flat shading is derived, not authored." :
                "Exact source indexed directions, without normalization."
        }.ToJsonString()));
    }

    /// <summary>Copies original vector bits into tightly packed little-endian owned storage.</summary>
    private static byte[] Encode(Vector3[] vectors, CancellationToken token)
    {
        var bytes = new byte[checked(vectors.Length * 12)];
        for (var index = 0; index < vectors.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var output = bytes.AsSpan(index * 12);
            BinaryPrimitives.WriteSingleLittleEndian(output, vectors[index].X);
            BinaryPrimitives.WriteSingleLittleEndian(output[4..], vectors[index].Y);
            BinaryPrimitives.WriteSingleLittleEndian(output[8..], vectors[index].Z);
        }
        return bytes;
    }

    /// <summary>Retains all four IEEE 754 patterns in JSON, including signed zero and nonfinite declarations.</summary>
    private static JsonArray Bits(Vector4 value) => new(BitConverter.SingleToInt32Bits(value.X),
        BitConverter.SingleToInt32Bits(value.Y), BitConverter.SingleToInt32Bits(value.Z), BitConverter.SingleToInt32Bits(value.W));

    /// <summary>Checks numeric direction/position storage without normalization or tolerance-based zero substitution.</summary>
    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
