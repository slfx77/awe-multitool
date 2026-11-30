// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains exact parsed OMT shape and material values independently of derived native-preview appearance.</summary>
/// <remarks>Packets describe parser output, not original compressed or unparsed chunk bytes. Optional strict-parser
/// declarations remain explicitly absent when the legacy parser did not retain them. No source or parser is owned.</remarks>
internal sealed class OmtAppearanceMetadata
{
    private const long MaximumBytes = 128L * 1024 * 1024;
    private const int MaximumIdentityCharacters = 32_768;
    private readonly string? _sourceIdentity;
    private long _bytes;

    /// <summary>Retains an explicit caller-owned container identity; null remains unknown rather than being inferred from entry names.</summary>
    /// <param name="sourceIdentity">The containing source identity used by the prepared document.</param>
    internal OmtAppearanceMetadata(string? sourceIdentity = null) => _sourceIdentity = sourceIdentity;

    /// <summary>Completed independently owned rows; a failed capture never appends a partial packet.</summary>
    internal List<SceneNativeState> States { get; } = [];

    /// <summary>Copies one selected shape's parsed fields and exact original archive-occurrence identity.</summary>
    /// <param name="shape">Borrowed original parser output before welding, basis conversion or triangulation.</param>
    /// <param name="entry">The exact selected directory entry; names and numeric fields are preserved unchanged.</param>
    /// <param name="directoryOrdinal">Original entry ordinal within the retained container directory.</param>
    /// <param name="node">Original selection node ordinal in the prepared document.</param>
    /// <param name="token">Cancels measurement and every variable-length packet write.</param>
    /// <exception cref="NotSupportedException">Identity, row, packet or aggregate native-state retention exceeds its explicit budget.</exception>
    /// <exception cref="OperationCanceledException">Capture is canceled before its complete row is published.</exception>
    internal void Capture(OmShape shape, ArchiveEntry entry, int directoryOrdinal, int node, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegative(directoryOrdinal);
        ArgumentOutOfRangeException.ThrowIfNegative(node);
        token.ThrowIfCancellationRequested();
        CheckIdentityCapacity(shape.Name, entry);
        var length = Measure(shape, token);
        if (length > SceneNativeState.MaximumRawBytes || length > MaximumBytes - _bytes)
            throw new NotSupportedException("OMT appearance source retention exceeds its 64 MiB shape or 128 MiB aggregate budget.");
        var json = Describe(shape, entry, directoryOrdinal);
        var retainedBytes = checked(length + 2L * json.Length);
        if (json.Length > SceneNativeState.MaximumPayloadCharacters || retainedBytes > MaximumBytes - _bytes)
            throw new NotSupportedException("OMT appearance source metadata exceeds its row or 128 MiB aggregate budget.");
        token.ThrowIfCancellationRequested();
        using var buffer = new MemoryStream((int)length);
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(shape.Version);
            writer.Write(shape.BytesConsumed);
            WriteVector(writer, shape.VisualSphere);
            writer.Write(shape.Vertices.Length);
            writer.Write(shape.Normals.Length);
            writer.Write(shape.Polygons.Length);
            foreach (var point in shape.Vertices)
            {
                token.ThrowIfCancellationRequested();
                WriteVector(writer, point);
            }
            foreach (var normal in shape.Normals)
            {
                token.ThrowIfCancellationRequested();
                WriteVector(writer, normal);
            }
            foreach (var polygon in shape.Polygons)
            {
                token.ThrowIfCancellationRequested();
                WritePolygon(writer, polygon, token);
            }
            WriteSource(writer, shape.Source, token);
        }
        token.ThrowIfCancellationRequested();
        if (buffer.Length != length)
            throw new InvalidDataException("OMT parsed-state packet length disagrees with its bounded layout.");
        var state = new SceneNativeState(new(SceneElementKind.Node, node), "awt.omt.appearance-shape", 1,
            json, rawBytes: buffer.GetBuffer().AsMemory(0, (int)length));
        token.ThrowIfCancellationRequested();
        States.Add(state);
        _bytes += retainedBytes;
    }

    /// <summary>Retains parsed material values before the preview derives an unlit material or binds its prepared image.</summary>
    /// <param name="material">Borrowed parser values; alpha is the parser's opacity, not reconstructed stored transparency.</param>
    /// <param name="entry">The exact original material directory entry.</param>
    /// <param name="directoryOrdinal">Original entry ordinal in the retained container directory.</param>
    /// <param name="materialIndex">The prepared material identity receiving this source state.</param>
    /// <param name="imageIndex">The prepared image bound by the caller, or null when no image is resolved.</param>
    /// <param name="token">Cancels before packet allocation and before publication.</param>
    /// <exception cref="NotSupportedException">Identity, row or aggregate retained-state limits would be exceeded.</exception>
    internal void CaptureMaterial(OmMaterial material, ArchiveEntry entry, int directoryOrdinal, int materialIndex,
        int? imageIndex, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegative(directoryOrdinal);
        ArgumentOutOfRangeException.ThrowIfNegative(materialIndex);
        if (imageIndex is < 0) throw new ArgumentOutOfRangeException(nameof(imageIndex));
        token.ThrowIfCancellationRequested();
        CheckIdentityCapacity(material.Name, entry);
        const int length = 69;
        var json = DescribeMaterial(material, entry, directoryOrdinal, materialIndex, imageIndex);
        var retainedBytes = length + 2L * json.Length;
        if (json.Length > SceneNativeState.MaximumPayloadCharacters || retainedBytes > MaximumBytes - _bytes)
            throw new NotSupportedException("OMT appearance material metadata exceeds its row or 128 MiB aggregate budget.");
        token.ThrowIfCancellationRequested();
        using var buffer = new MemoryStream(length);
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(material.Version); writer.Write(material.MaterialType); WriteFloat(writer, material.Alpha);
            WriteVector(writer, material.Diffuse); WriteVector(writer, material.Emission);
            WriteVector(writer, material.Specular); WriteVector(writer, material.Ambient);
            writer.Write(material.Gouraud); writer.Write(material.TextureChunkId); writer.Write(material.BytesConsumed);
        }
        token.ThrowIfCancellationRequested();
        if (buffer.Length != length)
            throw new InvalidDataException("OMT parsed material packet length disagrees with its bounded layout.");
        var state = new SceneNativeState(new(SceneElementKind.Material, materialIndex), "awt.omt.appearance-material", 1,
            json, rawBytes: buffer.GetBuffer().AsMemory(0, length));
        token.ThrowIfCancellationRequested();
        States.Add(state);
        _bytes += retainedBytes;
    }

    /// <summary>Shares row and identity budgets across material and shape captures before JSON or packet allocation.</summary>
    private void CheckIdentityCapacity(string name, ArchiveEntry entry)
    {
        if (States.Count >= ModelDocument.MaximumNativeStates)
            throw new NotSupportedException("OMT appearance source retention exceeds the 65,536 native-state row limit.");
        var identityCharacters = (long)(_sourceIdentity?.Length ?? 0) + name.Length + entry.Name.Length + entry.Directory.Length;
        if (identityCharacters > MaximumIdentityCharacters)
            throw new NotSupportedException("OMT appearance source identity exceeds its 32,768-character budget.");
    }

    /// <summary>Counts exact packet bytes, including optional parser declarations, before allocating retained geometry.</summary>
    private static long Measure(OmShape shape, CancellationToken token)
    {
        // Version, consumed extent, visual sphere, three domain counts and the strict-shape presence byte.
        long length = 37 + 12L * shape.Vertices.Length + 12L * shape.Normals.Length;
        foreach (var polygon in shape.Polygons)
        {
            token.ThrowIfCancellationRequested();
            // Corner count, normal XYZ, preview-sidedness byte, material ID, strict-polygon presence byte.
            length = checked(length + 22 + 16L * polygon.Vertices.Length);
            if (polygon.Source is { } source)
            {
                length += 23; // Original flags/sorting fields and the stream-link presence byte.
                if (source.MaterialLink is { } link) length += link.FilledFlag == 0 ? 2 : 10;
            }
            if (length > SceneNativeState.MaximumRawBytes)
                throw new NotSupportedException("OMT appearance parsed shape exceeds its 64 MiB packet budget.");
        }
        if (shape.Source is { } metadata)
            length = checked(length + 42 + 16L * metadata.BoundingSpheres.Count);
        return length;
    }

    /// <summary>Describes the original occurrence and a self-delimiting little-endian parsed-value packet.</summary>
    private string Describe(OmShape shape, ArchiveEntry entry, int directoryOrdinal) => new JsonObject
    {
        ["sourceIdentity"] = _sourceIdentity,
        ["directoryOrdinal"] = directoryOrdinal,
        ["chunkType"] = entry.Directory,
        ["chunkId"] = entry.Id,
        ["entryName"] = entry.Name,
        ["entryOffset"] = entry.Offset,
        ["entryLength"] = entry.Size,
        ["isCompressed"] = entry.IsCompressed,
        ["compressedLength"] = entry.CompressedSize,
        ["volume"] = entry.Volume,
        ["shapeName"] = shape.Name,
        ["revision"] = shape.Version,
        ["bytesConsumed"] = shape.BytesConsumed,
        ["positions"] = shape.Vertices.Length,
        ["normals"] = shape.Normals.Length,
        ["polygons"] = shape.Polygons.Length,
        ["hasStrictShapeMetadata"] = shape.Source is not null,
        ["retention"] = "Parsed original fields only; this packet is not the original encoded chunk or a claim that the parser retained unknown bytes.",
        ["encoding"] = "Little-endian int32/uint32/int16/uint16 and exact float32 bits; booleans use one byte (0 or 1).",
        ["packetLayout"] = "revision:i32, bytesConsumed:i32, visualSphere:float32[4], pointCount:i32, normalCount:i32, polygonCount:i32, " +
            "points:float32[pointCount*3], normals:float32[normalCount*3], polygons:polygon[polygonCount], hasStrictShape:u8, strictShape?:shapeMetadata",
        ["polygonLayout"] = "cornerCount:i32, normal:float32[3], twoSided:u8, materialChunkId:i32, " +
            "corners:(pointIndex:i32,normalIndex:i32,u:float32,v:float32)[cornerCount], hasStrictPolygon:u8, strictPolygon?:polygonMetadata",
        ["polygonMetadataLayout"] = "twoSidedFlag:u16, selectedFlag:u16, priorityKey:i16, userId:u32, correctSorting:float32, " +
            "backCorrectSorting:float32, sortReferencePoint:i16, loadMaterialFlag:u16, hasMaterialLink:u8, " +
            "materialLink?:(filledFlag:u16, if filledFlag!=0 then chunkTypeCode:u32,chunkId:i32)",
        ["shapeMetadataLayout"] = "globalSphere:float32[4], customFarZClip:float32, customFarZClipFlag:u16, sphereCount:i32, " +
            "boundingSpheres:float32[sphereCount*4], nonFiniteNormals:i32, zeroNormals:i32, nonFinitePolygonNormals:i32, zeroPolygonNormals:i32"
    }.ToJsonString();

    /// <summary>Describes the parsed material packet and its exact source occurrence without claiming stored-byte reconstruction.</summary>
    private string DescribeMaterial(OmMaterial material, ArchiveEntry entry, int directoryOrdinal, int materialIndex,
        int? imageIndex) => new JsonObject
        {
            ["sourceIdentity"] = _sourceIdentity,
            ["directoryOrdinal"] = directoryOrdinal,
            ["chunkType"] = entry.Directory,
            ["chunkId"] = entry.Id,
            ["entryName"] = entry.Name,
            ["entryOffset"] = entry.Offset,
            ["entryLength"] = entry.Size,
            ["isCompressed"] = entry.IsCompressed,
            ["compressedLength"] = entry.CompressedSize,
            ["volume"] = entry.Volume,
            ["materialName"] = material.Name,
            ["revision"] = material.Version,
            ["materialType"] = material.MaterialType,
            ["alphaBits"] = BitConverter.SingleToInt32Bits(material.Alpha),
            ["gouraud"] = material.Gouraud,
            ["textureChunkId"] = material.TextureChunkId,
            ["bytesConsumed"] = material.BytesConsumed,
            ["materialIndex"] = materialIndex,
            ["imageIndex"] = imageIndex,
            ["hasStrictMaterialMetadata"] = material.Source is not null,
            ["strictMetadataRetention"] = "Presence only; strict source conversion owns those additional declarations.",
            ["retention"] = "Exact parsed material properties before preview derivation; this packet is not the original encoded chunk.",
            ["alphaInterpretation"] = "OmMaterial.Alpha is parsed opacity (1 - stored alphaChannel), not the original stored transparency bits.",
            ["encoding"] = "Little-endian int32 and exact float32 bits; Gouraud uses one byte (0 or 1).",
            ["packetLayout"] = "revision:i32, materialType:i32, alpha:float32, diffuse:float32[3], emission:float32[3], " +
            "specular:float32[3], ambient:float32[3], gouraud:u8, textureChunkId:i32, bytesConsumed:i32"
        }.ToJsonString();

    /// <summary>Writes original polygon values in declared order without triangulation, normal repair or material resolution.</summary>
    private static void WritePolygon(BinaryWriter writer, OmPolygon polygon, CancellationToken token)
    {
        writer.Write(polygon.Vertices.Length);
        WriteVector(writer, polygon.Normal);
        writer.Write(polygon.TwoSided);
        writer.Write(polygon.MaterialChunkId);
        foreach (var corner in polygon.Vertices)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(corner.VertexIndex); writer.Write(corner.NormalIndex);
            WriteFloat(writer, corner.U); WriteFloat(writer, corner.V);
        }
        writer.Write(polygon.Source is not null);
        if (polygon.Source is not { } source) return;
        writer.Write(source.TwoSidedFlag); writer.Write(source.SelectedFlag); writer.Write(source.PriorityKey);
        writer.Write(source.UserId); WriteFloat(writer, source.CorrectSorting); WriteFloat(writer, source.BackCorrectSorting);
        writer.Write(source.SortReferencePoint); writer.Write(source.LoadMaterialFlag);
        writer.Write(source.MaterialLink is not null);
        if (source.MaterialLink is not { } link) return;
        writer.Write(link.FilledFlag);
        if (link.FilledFlag == 0) return;
        writer.Write(link.ChunkTypeCode!.Value); writer.Write(link.ChunkId!.Value);
    }

    /// <summary>Retains optional strict-parser shape metadata, leaving legacy omissions explicitly absent.</summary>
    private static void WriteSource(BinaryWriter writer, OmShapeSourceMetadata? source, CancellationToken token)
    {
        writer.Write(source is not null);
        if (source is null) return;
        WriteVector(writer, source.GlobalBoundingSphere);
        WriteFloat(writer, source.CustomFarZClip); writer.Write(source.CustomFarZClipFlag);
        writer.Write(source.BoundingSpheres.Count);
        foreach (var sphere in source.BoundingSpheres)
        {
            token.ThrowIfCancellationRequested();
            WriteVector(writer, sphere);
        }
        var normals = source.NormalSummary;
        writer.Write(normals.NonFiniteNormals); writer.Write(normals.ZeroNormals);
        writer.Write(normals.NonFinitePolygonNormals); writer.Write(normals.ZeroPolygonNormals);
    }

    /// <summary>Writes original XYZ float patterns, including NaN payloads and signed zero.</summary>
    private static void WriteVector(BinaryWriter writer, Vector3 value)
    {
        WriteFloat(writer, value.X); WriteFloat(writer, value.Y); WriteFloat(writer, value.Z);
    }

    /// <summary>Writes the original sphere center/radius float patterns without interpreting them.</summary>
    private static void WriteVector(BinaryWriter writer, Vector4 value)
    {
        WriteFloat(writer, value.X); WriteFloat(writer, value.Y); WriteFloat(writer, value.Z); WriteFloat(writer, value.W);
    }

    /// <summary>Writes IEEE 754 bits directly instead of normalizing, replacing or formatting the value.</summary>
    private static void WriteFloat(BinaryWriter writer, float value) => writer.Write(BitConverter.SingleToInt32Bits(value));
}
