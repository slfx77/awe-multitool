// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using SharedModelDocument = Slfx77.Multitool.Core.Models.ModelDocument;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains the independent OMT directory and reports every payload disposition, including unsupported content.</summary>
internal static class OmtModelNativeData
{
    /// <summary>Copies every directory declaration before any selected-shape filtering can hide source records.</summary>
    internal static void AddDirectory(OmtModelNativeBuffer native, OmtDirectory directory,
        OmtSourceDirectoryEntry selected, ModelSourceItem item, CancellationToken cancellationToken)
    {
        if (directory.SourceCensus.Count + directory.SourceEntries.Count > ModelSourceCoverage.MaximumElements)
            throw new NotSupportedException("OMT directory records and original payloads exceed the shared census budget.");
        foreach (var record in directory.SourceCensus)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var json = new JsonObject
            {
                ["ordinal"] = record.Ordinal,
                ["kind"] = record.Kind.ToString(),
                ["parentOrdinal"] = record.ParentOrdinal,
                ["entryOrdinal"] = record.EntryOrdinal,
                ["freeBlockOrdinal"] = record.FreeBlockOrdinal,
                ["declaredCount"] = record.DeclaredCount,
                ["type"] = record.Type,
                ["containerVersion"] = directory.Version,
                ["selectedShapeOrdinal"] = selected.Ordinal
            };
            if (record.EntryOrdinal is { } entryOrdinal)
            {
                var entry = directory.SourceEntries[entryOrdinal];
                json["id"] = entry.Id; json["type"] = entry.Type;
                json["payloadOffset"] = entry.Offset; json["payloadLength"] = entry.Length;
                json["typeOrdinal"] = entry.TypeOrdinal; json["indexWithinType"] = entry.IndexWithinType;
                json["nameLength"] = entry.Name.Length;
                if (entry.Name.Length <= 4096) json["name"] = entry.Name;
                else
                {
                    // Original Latin-1 text is segmented only for the per-row JSON budget, never truncated.
                    for (var offset = 0; offset < entry.Name.Length; offset += 4096)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        native.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.omt.directory-name", 1,
                            new JsonObject
                            {
                                ["entryOrdinal"] = entryOrdinal,
                                ["characterOffset"] = offset,
                                ["text"] = entry.Name.Substring(offset, Math.Min(4096, entry.Name.Length - offset))
                            }.ToJsonString()));
                    }
                }
            }
            if (record.FreeBlockOrdinal is { } freeOrdinal)
            {
                var free = directory.FreeBlocks[freeOrdinal];
                json["freeOffset"] = free.Offset; json["freeLength"] = free.Size;
            }
            native.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.omt.directory", 1, json.ToJsonString(),
                new SceneSourceLocation(item.Reference.SourceId, $"omt.directory:{record.Ordinal}", record.Offset, record.Length, item.Reference)));
        }
    }

    /// <summary>Hashes the original borrowed container with fixed buffers and optionally retains bounded full-detail chunks.</summary>
    internal static string HashSource(BorrowedBinaryReader input, OmtModelNativeBuffer native,
        ModelReadContext context, CancellationToken cancellationToken)
    {
        var full = context.NativeDetail == ModelNativeDetail.Full;
        if (full && input.Length > SharedModelDocument.MaximumNativePayloadBytes - native.PayloadBytes - 65536)
            throw new NotSupportedException("Full OMT source bytes exceed the remaining shared native-payload budget; metadata inspection remains available.");
        var buffer = new byte[(int)Math.Min(input.Length, full ? 16 * 1024 * 1024 : 65536)];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (long offset = 0; offset < input.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = (int)Math.Min(buffer.Length, input.Length - offset);
            input.Read(offset, buffer.AsSpan(0, count));
            hash.AppendData(buffer, 0, count);
            if (full)
                native.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.omt.raw", 1,
                    new JsonObject { ["offset"] = offset, ["length"] = count, ["containerLength"] = input.Length }.ToJsonString(),
                    new SceneSourceLocation(context.Item.Reference.SourceId, byteOffset: offset, byteLength: count,
                        assetReference: context.Item.Reference), buffer.AsMemory(0, count)));
            offset += count;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Classifies the original directory and payload domains independently from the successful mesh/material output lists.</summary>
    internal static ModelSourceCoverage Coverage(OmtDirectory directory, OmtSourceDirectoryEntry selected,
        IReadOnlySet<int> used, ModelReadContext context, CancellationToken cancellationToken)
    {
        var elements = new List<ModelSourceElement>();
        var dispositions = new List<ModelSourceClassification>();
        foreach (var record in directory.SourceCensus)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = $"omt.directory:{record.Ordinal}";
            elements.Add(new(id, $"directory.{record.Kind}"));
            dispositions.Add(new(id, ModelSourceCoverageKind.NativeOnly, "Exact directory declarations and original extents retained in awt.omt.directory."));
        }
        foreach (var entry in directory.SourceEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = $"omt.chunk:{entry.Ordinal}";
            elements.Add(new(id, $"chunk.{entry.Type}"));
            if (entry.Ordinal == selected.Ordinal)
                dispositions.Add(new(id, ModelSourceCoverageKind.Typed));
            else if (used.Contains(entry.Ordinal))
                dispositions.Add(new(id, ModelSourceCoverageKind.NativeOnly,
                    "Original material/canvas content retained with a typed projection; lighting, sampling and decoded-image interpretation limits remain explicit."));
            else
                dispositions.Add(new(id, context.NativeDetail == ModelNativeDetail.Full ? ModelSourceCoverageKind.NativeOnly : ModelSourceCoverageKind.Dropped,
                    entry.Type == OmtFile.ShapeType ? "A different shape occurrence is selected; this shape is not merged into a scene." :
                    "Payload is outside the selected model dependency graph or has no supported semantic adapter; no animation or other behavior is inferred."));
        }
        return new ModelSourceCoverage(context.Item.Reference,
            "Complete strict original directory records and every declared chunk occurrence are counted before shape/dependency interpretation; names and signed IDs do not establish occurrence identity.",
            elements, dispositions, cancellationToken);
    }
}
