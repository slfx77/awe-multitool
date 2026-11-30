// SPDX-License-Identifier: 0BSD
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Copies parsed Granny 2 container fields and encoded sections independently of prepared appearance.</summary>
/// <remarks>Packets preserve section order and original stored bytes, including compression. They do not
/// represent an entire encoded file: unparsed header fields, magic, padding and gaps are not retained.</remarks>
internal static class Gr2AppearanceMetadata
{
    private const long MaximumBytes = 128L * 1024 * 1024;
    private const int MaximumIdentityCharacters = 32768;
    private const int PacketHeaderBytes = 52;

    /// <summary>Retains model and optional explicitly parsed animation sources without keeping their parser trees.</summary>
    /// <param name="model">The borrowed parsed model source.</param>
    /// <param name="animation">An explicit parsed clip source, or null when only semantic clips are available.</param>
    /// <param name="sourceIdentity">The exact model input identity, or null when unknown.</param>
    /// <param name="animationIdentity">The exact explicit animation input identity, or null when unknown.</param>
    /// <param name="cancellationToken">Cancels admission, packet copying and publication.</param>
    /// <returns>Owned document-level snapshots in model-then-animation and original section order.</returns>
    /// <exception cref="NotSupportedException">Identity, row count, packet or total retained bytes exceed the bounded budget.</exception>
    /// <exception cref="OperationCanceledException">The preparation was canceled; no partial result is returned.</exception>
    internal static IReadOnlyList<SceneNativeState> Capture(Gr2TypeTree model, Gr2TypeTree? animation,
        string? sourceIdentity, string? animationIdentity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        cancellationToken.ThrowIfCancellationRequested();
        var modelSource = model.File.Container;
        var animationSource = animation?.File.Container;
        long rows = 1L + modelSource.Sections.Count;
        if (animationSource is not null) rows += 1L + animationSource.Sections.Count;
        if (rows > ModelDocument.MaximumNativeStates)
            throw new NotSupportedException("Granny 2 appearance retention exceeds 65,536 native-state rows.");

        long bytes = 0;
        AdmitRaw(modelSource, sourceIdentity, ref bytes, cancellationToken);
        if (animationSource is not null)
            AdmitRaw(animationSource, animationIdentity, ref bytes, cancellationToken);

        var plans = new List<(string Json, int RawLength)>((int)rows);
        Plan(model, "model", 0, sourceIdentity, plans, ref bytes, cancellationToken);
        if (animation is not null)
            Plan(animation, "animation", 1, animationIdentity, plans, ref bytes, cancellationToken);

        var states = new List<SceneNativeState>((int)rows);
        var planIndex = 0;
        Copy(modelSource, plans, ref planIndex, states, cancellationToken);
        if (animationSource is not null)
            Copy(animationSource, plans, ref planIndex, states, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return states.AsReadOnly();
    }

    /// <summary>Checks all source counts and raw lengths before creating packet or metadata allocations.</summary>
    private static void AdmitRaw(Gr2Container source, string? identity, ref long bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if ((long)source.Name.Length + (identity?.Length ?? 0) > MaximumIdentityCharacters)
            throw new NotSupportedException("Granny 2 appearance source name and identity exceed 32,768 characters.");
        AdmitLength(PacketHeaderBytes + 4L * source.ExtraTags.Count, ref bytes);
        foreach (var section in source.Sections)
        {
            token.ThrowIfCancellationRequested();
            AdmitLength(SectionLength(section), ref bytes);
        }
    }

    /// <summary>Rejects a raw packet or aggregate reservation that exceeds the retention allowance.</summary>
    private static void AdmitLength(long length, ref long bytes)
    {
        if (length > SceneNativeState.MaximumRawBytes || length > MaximumBytes - bytes)
            throw new NotSupportedException("Granny 2 appearance retention exceeds its 64 MiB state or 128 MiB aggregate budget.");
        bytes += length;
    }

    /// <summary>Measures a section descriptor, exact encoded bytes and ordered fixed-width table entries without copying them.</summary>
    private static long SectionLength(Gr2Section section) => PacketHeaderBytes + (long)section.Data.Length +
        12L * section.Relocations.Count + 16L * section.Marshalling.Count;

    /// <summary>Admits bounded UTF-16 metadata for every row before any raw packet is allocated.</summary>
    private static void Plan(Gr2TypeTree tree, string role, int sourceOrdinal, string? identity,
        List<(string Json, int RawLength)> plans, ref long bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var source = tree.File.Container;
        AddPlan(new JsonObject
        {
            ["role"] = role,
            ["sourceOrdinal"] = sourceOrdinal,
            ["sourceName"] = source.Name,
            ["sourceIdentity"] = identity,
            ["formatVersion"] = source.Version,
            ["artToolInfo"] = AuthoringMetadata(tree, token),
            ["headerFormat"] = source.HeaderFormat,
            ["headerSize"] = source.HeaderSize,
            ["totalSize"] = source.TotalSize,
            ["crc"] = source.Crc,
            ["sectionArrayOffset"] = source.SectionArrayOffset,
            ["sectionCount"] = source.Sections.Count,
            ["rootTypeSection"] = source.RootTypeDefinition.Section,
            ["rootTypeOffset"] = source.RootTypeDefinition.Offset,
            ["rootObjectSection"] = source.RootObject.Section,
            ["rootObjectOffset"] = source.RootObject.Offset,
            ["typeTag"] = source.TypeTag,
            ["extraTagCount"] = source.ExtraTags.Count,
            ["encoding"] = "little-endian",
            ["packetLayout"] = "headerSize:i32,headerFormat:u32,version:u32,totalSize:i32,crc:u32,sectionArrayOffset:i32,rootTypeSection:i32,rootTypeOffset:i32,rootObjectSection:i32,rootObjectOffset:i32,typeTag:u32,sectionCount:i32,extraTagCount:i32,extraTags:u32[]",
            ["retention"] = "Parsed container fields and ordered section packets; unparsed header fields, magic, padding and gaps are not retained."
        }, checked(PacketHeaderBytes + 4 * source.ExtraTags.Count), plans, ref bytes, token);
        for (var ordinal = 0; ordinal < source.Sections.Count; ordinal++)
        {
            token.ThrowIfCancellationRequested();
            var section = source.Sections[ordinal];
            AddPlan(new JsonObject
            {
                ["role"] = role,
                ["sourceOrdinal"] = sourceOrdinal,
                ["sectionOrdinal"] = ordinal,
                ["sectionIndex"] = section.Index,
                ["compression"] = (uint)section.Compression,
                ["dataOffset"] = section.DataOffset,
                ["dataSize"] = section.DataSize,
                ["encodedLength"] = section.Data.Length,
                ["expandedDataSize"] = section.ExpandedDataSize,
                ["alignment"] = section.Alignment,
                ["first16Bit"] = section.First16Bit,
                ["first8Bit"] = section.First8Bit,
                ["relocationsOffset"] = section.RelocationsOffset,
                ["relocationCount"] = section.Relocations.Count,
                ["marshallingOffset"] = section.MarshallingOffset,
                ["marshallingCount"] = section.Marshalling.Count,
                ["encoding"] = "little-endian descriptor and tables; section data remains encoded",
                ["packetLayout"] = "index:i32,compression:u32,dataOffset:i32,dataSize:i32,expandedDataSize:i32,alignment:i32,first16Bit:i32,first8Bit:i32,relocationsOffset:i32,relocationCount:i32,marshallingOffset:i32,marshallingCount:i32,encodedLength:i32,encodedData:u8[],relocations:(sourceOffset:i32,targetSection:i32,targetOffset:i32)[],marshalling:(count:i32,offset:i32,typeSection:i32,typeOffset:i32)[]",
                ["retention"] = "Exact parsed descriptor, stored section bytes and original table order; expanded section bytes are not copied."
            }, checked((int)SectionLength(section)), plans, ref bytes, token);
        }
    }

    /// <summary>Projects bounded authoring metadata without selecting physical units for the scene.</summary>
    private static JsonObject? AuthoringMetadata(Gr2TypeTree tree, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var declaration = tree.RootObject.Members.FirstOrDefault(
            member => member.Definition.Name == "ArtToolInfo");
        if (declaration is null || declaration.Definition.ElementCount != 1 ||
            declaration.Definition.Type is not (Gr2MemberType.Reference or
                Gr2MemberType.Inline or Gr2MemberType.VariantReference))
            return null;
        var source = declaration.ReadObject();
        if (source is null) return null;

        var payload = new JsonObject
        {
            ["interpretation"] = "Original ArtToolInfo authoring metadata; this does not establish game-world physical scale or select ModelDocument.Units."
        };
        var name = Scalar(source, "FromArtToolName", Gr2MemberType.String);
        if (name is not null) payload["fromArtToolName"] = ToolName(name, token);
        var major = Scalar(source, "ArtToolMajorRevision", Gr2MemberType.Int32);
        if (major is not null) payload["artToolMajorRevision"] = major.ReadInt32();
        var minor = Scalar(source, "ArtToolMinorRevision", Gr2MemberType.Int32);
        if (minor is not null) payload["artToolMinorRevision"] = minor.ReadInt32();
        var units = Scalar(source, "UnitsPerMeter", Gr2MemberType.Real32);
        if (units is not null)
        {
            // Read the original word before floating arithmetic, preserving NaN payloads and signed zero.
            var bits = tree.File.ReadUInt32(units.Address);
            payload["unitsPerMeterFloat32Bits"] = bits;
            var value = BitConverter.UInt32BitsToSingle(bits);
            if (float.IsFinite(value))
            {
                payload["unitsPerMeter"] = value;
                if (value > 0)
                    payload["authoredMetersPerUnit"] = 1d / value;
            }
        }
        token.ThrowIfCancellationRequested();
        return payload;
    }

    /// <summary>Selects only a matching scalar declaration; other original schemas remain in the raw packets.</summary>
    private static Gr2ObjectMember? Scalar(Gr2Object source, string name, Gr2MemberType type) =>
        source.Members.FirstOrDefault(member => member.Definition.Name == name &&
            member.Definition.Type == type && member.Definition.ElementCount == 1);

    /// <summary>Bounds the original Windows-1252 name before allocating its decoded representation.</summary>
    private static string? ToolName(Gr2ObjectMember member, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = member.Owner.Tree.File;
        if (file.ReadPointer(member.Address) is not { } target) return null;
        var remaining = file.Sections[target.Section].Data.Span[target.Offset..];
        var bounded = remaining[..Math.Min(remaining.Length, MaximumIdentityCharacters + 1)];
        if (bounded.IndexOf((byte)0) < 0 && remaining.Length > MaximumIdentityCharacters)
            throw new NotSupportedException("Granny 2 authoring tool name exceeds 32,768 characters.");
        var name = file.ReadString(target);
        token.ThrowIfCancellationRequested();
        return name;
    }

    /// <summary>Reserves the actual metadata text in addition to previously admitted raw bytes.</summary>
    private static void AddPlan(JsonObject payload, int rawLength, List<(string Json, int RawLength)> plans,
        ref long bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var json = payload.ToJsonString();
        var textBytes = 2L * json.Length;
        if (json.Length > SceneNativeState.MaximumPayloadCharacters ||
            textBytes > SceneNativeState.MaximumRawBytes - rawLength || textBytes > MaximumBytes - bytes)
            throw new NotSupportedException("Granny 2 appearance raw and metadata retention exceeds its 64 MiB state or 128 MiB aggregate budget.");
        token.ThrowIfCancellationRequested();
        plans.Add((json, rawLength));
        bytes += textBytes;
    }

    /// <summary>Creates the already-admitted container and section snapshots in original order.</summary>
    private static void Copy(Gr2Container source, List<(string Json, int RawLength)> plans, ref int planIndex,
        List<SceneNativeState> states, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var plan = plans[planIndex++];
        var packet = ContainerPacket(source, plan.RawLength, token);
        Append("awt.gr2.appearance-container", plan.Json, packet, states, token);
        foreach (var section in source.Sections)
        {
            token.ThrowIfCancellationRequested();
            plan = plans[planIndex++];
            packet = SectionPacket(section, plan.RawLength, token);
            Append("awt.gr2.appearance-section", plan.Json, packet, states, token);
        }
    }

    /// <summary>Serializes every exposed container header value and exact extra-tag sequence as fixed-width integers.</summary>
    private static byte[] ContainerPacket(Gr2Container source, int length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var bytes = new byte[length];
        using var stream = new MemoryStream(bytes, writable: true);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(source.HeaderSize);
        writer.Write(source.HeaderFormat);
        writer.Write(source.Version);
        writer.Write(source.TotalSize);
        writer.Write(source.Crc);
        writer.Write(source.SectionArrayOffset);
        writer.Write(source.RootTypeDefinition.Section);
        writer.Write(source.RootTypeDefinition.Offset);
        writer.Write(source.RootObject.Section);
        writer.Write(source.RootObject.Offset);
        writer.Write(source.TypeTag);
        writer.Write(source.Sections.Count);
        writer.Write(source.ExtraTags.Count);
        foreach (var tag in source.ExtraTags)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(tag);
        }
        if (stream.Position != length) throw new InvalidOperationException("Granny 2 container changed during source retention.");
        return bytes;
    }

    /// <summary>Copies stored section data in bounded chunks and serializes original relocation and marshalling order.</summary>
    private static byte[] SectionPacket(Gr2Section section, int length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var bytes = new byte[length];
        using var stream = new MemoryStream(bytes, writable: true);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(section.Index);
        writer.Write((uint)section.Compression);
        writer.Write(section.DataOffset);
        writer.Write(section.DataSize);
        writer.Write(section.ExpandedDataSize);
        writer.Write(section.Alignment);
        writer.Write(section.First16Bit);
        writer.Write(section.First8Bit);
        writer.Write(section.RelocationsOffset);
        writer.Write(section.Relocations.Count);
        writer.Write(section.MarshallingOffset);
        writer.Write(section.Marshalling.Count);
        writer.Write(section.Data.Length);
        const int chunkSize = 64 * 1024;
        for (var offset = 0; offset < section.Data.Length; offset += chunkSize)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(section.Data.Span.Slice(offset, Math.Min(chunkSize, section.Data.Length - offset)));
        }
        foreach (var relocation in section.Relocations)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(relocation.SourceOffset);
            writer.Write(relocation.Target.Section);
            writer.Write(relocation.Target.Offset);
        }
        foreach (var marshalling in section.Marshalling)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(marshalling.Count);
            writer.Write(marshalling.Offset);
            writer.Write(marshalling.Type.Section);
            writer.Write(marshalling.Type.Offset);
        }
        if (stream.Position != length) throw new InvalidOperationException("Granny 2 section changed during source retention.");
        return bytes;
    }

    /// <summary>Publishes an owned packet only after copying and cancellation have both completed.</summary>
    private static void Append(string kind, string json, byte[] packet, List<SceneNativeState> states,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var state = new SceneNativeState(new(SceneElementKind.Document), kind, 1, json, rawBytes: packet);
        token.ThrowIfCancellationRequested();
        states.Add(state);
    }
}
