// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owned source-local geometry and complete skin bindings prepared once for native and compatibility consumers.</summary>
internal sealed class GrnGeometryPreparation
{
    private const int Vec3Stride = 12;
    private const int UvHeader = 4;
    private const int UvStride = 12;
    private const int NoUvEntryStride = 4;
    private const int SingleUvEntryStride = 16;
    private const int DualUvEntryStride = 28;
    private const long MaximumGeometryBytes = 512L * 1024 * 1024;

    /// <summary>Retains completed buffers without borrowing source records.</summary>
    /// <param name="meshId">Original one-based binding ID used for labels.</param>
    /// <param name="materialIndex">Original joined material index.</param>
    /// <param name="vertices">Duplicated render vertices with unchanged normals and UVs.</param>
    /// <param name="indices">Existing surviving triangle order.</param>
    /// <param name="vertexSkin">Four-slot bindings plus complete influences where the source supplied more.</param>
    private GrnGeometryPreparation(int meshId, int materialIndex, SceneVertex[] vertices, int[] indices,
        ModelVertexSkin[] vertexSkin)
    {
        MeshId = meshId;
        MaterialIndex = materialIndex;
        Vertices = vertices;
        Indices = indices;
        VertexSkin = vertexSkin;
    }

    /// <summary>Gets the source binding ID used by existing mesh labels.</summary>
    internal int MeshId { get; }
    /// <summary>Gets the original joined material index.</summary>
    internal int MaterialIndex { get; }
    /// <summary>Gets prepared source-local vertices; callers must not mutate the owned snapshot.</summary>
    internal SceneVertex[] Vertices { get; }
    /// <summary>Gets surviving triangle indices; callers must not mutate the owned snapshot.</summary>
    internal int[] Indices { get; }
    /// <summary>Gets prepared skin bindings retaining every supported influence.</summary>
    internal ModelVertexSkin[] VertexSkin { get; }

    /// <summary>Reuses Granny 1's paired position/render-vertex and dual-UV interpretation without constructing a model document.</summary>
    /// <param name="source">Borrowed joined source records, needed only until this call returns.</param>
    /// <param name="boneCount">The model's source bone palette extent.</param>
    /// <param name="cancellationToken">Cancels skin parsing and triangle emission before publication.</param>
    /// <param name="maximumWorkingBytes">The remaining aggregate geometry estimate available for this binding.</param>
    /// <returns>Owned geometry, or null under the existing missing or unusable triangle rules.</returns>
    /// <exception cref="NotSupportedException">Expanded geometry exceeds the 512 MiB preparation estimate.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled.</exception>
    internal static GrnGeometryPreparation? Prepare(GrnMeshSource source, int boneCount,
        CancellationToken cancellationToken = default, long maximumWorkingBytes = MaximumGeometryBytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var positions = source.PositionRecord;
        var normals = source.NormalRecord;
        var primaryTexCoords = source.PrimaryTexCoordRecord;
        var secondaryTexCoords = source.SecondaryTexCoordRecord;
        var topology = source.TopologyRecord;
        var uvIndices = source.UvIndexRecord;
        var skin = source.SkinRecord;
        var skinBones = source.SkinBones;
        var pos = positions.Payload.Span;
        var nrm = normals is not null ? normals.Payload.Span : default;
        var idx = topology.Payload.Span;
        var e06 = uvIndices.Payload.Span;

        var positionCount = pos.Length / Vec3Stride;
        var normalCount = nrm.Length / Vec3Stride;
        var topologyCapacity = idx.Length / 24;
        var declaredTriangles = e06.Length >= UvHeader ? LittleEndian.U32(e06, 0) : 0;
        var uvBytes = e06.Length >= UvHeader ? e06.Length - UvHeader : 0;
        var uvEntryStride = declaredTriangles > 0 && declaredTriangles <= int.MaxValue &&
                            uvBytes % declaredTriangles == 0
            ? uvBytes / (int)declaredTriangles
            : 0;
        if (uvEntryStride is not (NoUvEntryStride or SingleUvEntryStride or DualUvEntryStride))
        {
            uvEntryStride = 0;
        }

        var realTriangles = uvEntryStride == 0 ? 0 : (int)declaredTriangles;
        var texCoords = uvEntryStride == DualUvEntryStride ? secondaryTexCoords : primaryTexCoords;
        var uv = texCoords is not null ? texCoords.Payload.Span : default;
        var uvCount = uv.Length >= UvHeader ? (uv.Length - UvHeader) / UvStride : 0;
        if (positionCount == 0 || realTriangles == 0 || realTriangles > topologyCapacity)
        {
            return null;
        }

        var estimate = checked(128L * positionCount + 768L * realTriangles + 8L * source.SkinRecord.Payload.Length);
        if (estimate > Math.Min(MaximumGeometryBytes, maximumWorkingBytes))
            throw new NotSupportedException("Granny 1 expanded geometry exceeds its 512 MiB preparation estimate.");
        var bindings = GrnModelBuilder.ParseSkin(skin, positionCount, boneCount, skinBones, cancellationToken);

        var map = new Dictionary<(int RenderVertex, int Uv), int>();
        var vertices = new List<SceneVertex>();
        var vertexSkins = new List<ModelVertexSkin>();
        var indices = new List<int>();

        for (var i = 0; i < realTriangles; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var triangle = new int[3];
            var ok = true;
            for (var j = 0; j < 3; j++)
            {
                // Each real-triangle corner names both a deformable position (the even index) and a render
                // vertex (the odd, partner index). Position drives the skin; the render vertex carries the
                // normal, one per render vertex in 0802 — there are more render vertices than positions
                // (hard edges and UV seams split a position into several), so a normal read by position
                // index is the wrong one, which shades the model as a mass of black facets.
                var position = (int)LittleEndian.U32(idx, i * 24 + j * 4);
                var renderVertex = (int)LittleEndian.U32(idx, i * 24 + 12 + j * 4);
                // Four models interleave a second UV channel per corner:
                // {sequence, uv0[0], uv1[0], uv0[1], uv1[1], uv0[2], uv1[2]}. The second channel
                // is the normalized texture-atlas UV; the first is auxiliary/projected data.
                var texel = -1;
                if (uvEntryStride != NoUvEntryStride)
                {
                    var uvCornerStride = uvEntryStride == DualUvEntryStride ? 8 : 4;
                    var uvChannelOffset = uvEntryStride == DualUvEntryStride ? 4 : 0;
                    texel = (int)LittleEndian.U32(
                        e06, UvHeader + i * uvEntryStride + 4 + uvChannelOffset + j * uvCornerStride);
                }

                if ((uint)position >= (uint)positionCount)
                {
                    ok = false;
                    break;
                }

                if (!map.TryGetValue((renderVertex, texel), out var vertex))
                {
                    vertex = vertices.Count;
                    map[(renderVertex, texel)] = vertex;
                    vertices.Add(new SceneVertex(
                        Vec3(pos, position * Vec3Stride),
                        (uint)renderVertex < (uint)normalCount
                            ? Vec3(nrm, renderVertex * Vec3Stride)
                            : Vector3.UnitZ,
                        Vector4.One,
                        (uint)texel < (uint)uvCount
                            ? Vec2(uv, UvHeader + texel * UvStride)
                            : Vector2.Zero));
                    vertexSkins.Add(bindings[position]);
                }

                triangle[j] = vertex;
            }

            if (ok)
            {
                indices.Add(triangle[0]);
                indices.Add(triangle[1]);
                indices.Add(triangle[2]);
            }
        }

        if (indices.Count == 0)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new GrnGeometryPreparation(source.MeshId, source.MaterialIndex, [.. vertices], [.. indices], [.. vertexSkins]);
    }

    /// <summary>Reads one little-endian source vector without changing its components.</summary>
    /// <param name="span">Borrowed source table bytes.</param>
    /// <param name="offset">Byte offset of three single-precision components.</param>
    /// <returns>The original position or normal.</returns>
    private static Vector3 Vec3(ReadOnlySpan<byte> span, int offset) =>
        new(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4), LittleEndian.F32(span, offset + 8));

    /// <summary>Reads the first two components of an existing source UV tuple.</summary>
    /// <param name="span">Borrowed source UV bytes.</param>
    /// <param name="offset">Byte offset of the tuple.</param>
    /// <returns>Unchanged source U and V values.</returns>
    private static Vector2 Vec2(ReadOnlySpan<byte> span, int offset) =>
        new(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4));
}
