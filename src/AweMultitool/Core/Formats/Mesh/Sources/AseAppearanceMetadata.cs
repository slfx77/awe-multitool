// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains parsed original and donor frame data separately from derived presentation geometry.</summary>
internal sealed class AseAppearanceMetadata
{
    private const long MaximumBytes = 128L * 1024 * 1024;
    private long _bytes;
    internal List<SceneNativeState> States { get; } = [];

    /// <summary>Copies every parsed field in a bounded frame packet, including geometry of hidden rig objects.</summary>
    /// <param name="obj">The borrowed unmodified source or donor object.</param>
    /// <param name="node">The presentation node retaining the original source object ordinal.</param>
    /// <param name="role">Whether this packet is original source data or a borrowed donor surface.</param>
    /// <param name="token">Cancellation observed through each copied source domain.</param>
    internal void Capture(AseGeometryObject obj, int node, string role, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if ((long)States.Count + 1 + obj.Frames.Count > ModelDocument.MaximumNativeStates)
            throw new NotSupportedException("ASE appearance source retention exceeds the 65,536 native-state row limit.");
        var matrix = obj.NodeTransform;
        States.Add(new SceneNativeState(new(SceneElementKind.Node, node), "awt.ase.appearance-object", 1,
            new JsonObject
            {
                ["role"] = role,
                ["name"] = obj.Name,
                ["materialRef"] = obj.MaterialRef,
                ["referenceTransform"] = new JsonArray(matrix.M11, matrix.M12, matrix.M13, matrix.M14,
                    matrix.M21, matrix.M22, matrix.M23, matrix.M24, matrix.M31, matrix.M32, matrix.M33, matrix.M34,
                    matrix.M41, matrix.M42, matrix.M43, matrix.M44),
                ["transformUse"] = "Reference only; parsed mesh positions are already in source world space."
            }.ToJsonString()));
        for (var index = 0; index < obj.Frames.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var frame = obj.Frames[index];
            var length = checked(12L * frame.Vertices.Length + 16L * frame.Faces.Length +
                8L * frame.TexCoords.Length + 12L * frame.SourceTexCoords.Length + 12L * frame.TexFaces.Length +
                12L * frame.CornerNormals.Length + 12L * frame.FaceNormals.Length + 4L * frame.CornerNormalVertexIndices.Length);
            if (length > SceneNativeState.MaximumRawBytes || length > MaximumBytes - _bytes)
                throw new NotSupportedException("ASE appearance source retention exceeds its 64 MiB frame or 128 MiB aggregate budget.");
            using var buffer = new MemoryStream((int)length);
            using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                Write(writer, frame.Vertices, token);
                foreach (var face in frame.Faces)
                {
                    token.ThrowIfCancellationRequested();
                    writer.Write(face.A); writer.Write(face.B); writer.Write(face.C); writer.Write(face.MaterialId);
                }
                foreach (var uv in frame.TexCoords)
                {
                    token.ThrowIfCancellationRequested();
                    writer.Write(uv.X); writer.Write(uv.Y);
                }
                Write(writer, frame.SourceTexCoords, token);
                foreach (var face in frame.TexFaces)
                {
                    token.ThrowIfCancellationRequested();
                    writer.Write(face.A); writer.Write(face.B); writer.Write(face.C);
                }
                Write(writer, frame.CornerNormals, token);
                Write(writer, frame.FaceNormals, token);
                foreach (var point in frame.CornerNormalVertexIndices)
                {
                    token.ThrowIfCancellationRequested();
                    writer.Write(point);
                }
            }
            token.ThrowIfCancellationRequested();
            States.Add(new SceneNativeState(new(SceneElementKind.Node, node), "awt.ase.appearance-frame", 1,
                new JsonObject
                {
                    ["role"] = role,
                    ["frameIndex"] = index,
                    ["timeValue"] = frame.TimeValue,
                    ["encoding"] = "Sequential little-endian float32 vectors and int32 indices, in the field order listed below.",
                    ["positions"] = frame.Vertices.Length,
                    ["facesAbcMaterial"] = frame.Faces.Length,
                    ["portableUv"] = frame.TexCoords.Length,
                    ["sourceUvw"] = frame.SourceTexCoords.Length,
                    ["textureFacesAbc"] = frame.TexFaces.Length,
                    ["cornerNormals"] = frame.CornerNormals.Length,
                    ["faceNormals"] = frame.FaceNormals.Length,
                    ["normalPointIndices"] = frame.CornerNormalVertexIndices.Length
                }.ToJsonString(), rawBytes: buffer.GetBuffer().AsMemory(0, (int)length)));
            _bytes += length;
        }
    }

    /// <summary>Copies float32 vector bits in original XYZ order without normalization or finite-value replacement.</summary>
    private static void Write(BinaryWriter writer, Vector3[] values, CancellationToken token)
    {
        foreach (var value in values)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z);
        }
    }
}
