// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns the original constituents of a Granny 2 texture without decoding or choosing an image.</summary>
/// <remarks>Images and mips are constituents of one reflected texture, not competing decoded candidates.</remarks>
internal static class Gr2TextureInspection
{
    internal const int MaximumEntries = 65_536;
    internal const long MaximumImageBytes = 512L * 1024 * 1024;
    private const int MaximumMetadataCharacters = 16 * 1024 * 1024;
    private const int MaximumLabelCharacters = 65_536;
    private const int MaximumLayoutComponents = 256;
    private const string Container = "awt.gr2.texture-mip";

    /// <summary>Copies every original image/mip payload after checking the entire texture's retained-byte budget.</summary>
    /// <param name="texture">Borrowed reflected texture; no parser or source storage survives the call.</param>
    /// <param name="fallbackName">Label when the original source filename is absent or blank.</param>
    /// <param name="sourceIdentity">Optional exact source occurrence used with section/object identities.</param>
    /// <param name="cancellationToken">Cancellation before traversal, between rows and before copying each payload.</param>
    /// <returns>Owned source images, including explicit missing rows and empty authored payloads.</returns>
    /// <exception cref="InvalidDataException">A reflected pointer or table extent is malformed.</exception>
    /// <exception cref="NotSupportedException">Retained rows, bytes, labels or metadata exceed their bounds.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels inspection.</exception>
    internal static IReadOnlyList<SceneImage> Read(Gr2Object texture, string fallbackName, string? sourceIdentity,
        CancellationToken cancellationToken = default) =>
        Read(texture, fallbackName, sourceIdentity, MaximumImageBytes, cancellationToken);

    /// <summary>Applies the caller's remaining byte budget before copying any texture constituent.</summary>
    /// <param name="texture">Borrowed reflected texture.</param><param name="fallbackName">Fallback display label.</param>
    /// <param name="sourceIdentity">Optional exact source occurrence.</param>
    /// <param name="maximumRetainedBytes">Remaining aggregate budget from zero through 512 MiB; empty content needs no bytes.</param>
    /// <param name="cancellationToken">Cancellation across traversal and ownership transfer.</param>
    /// <returns>Read-only owned constituents in original image and mip order.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The remaining budget is negative or above 512 MiB.</exception>
    /// <exception cref="InvalidDataException">An original pointer or table is malformed.</exception>
    /// <exception cref="NotSupportedException">A retention bound or unsupported pointer-based pixel layout is encountered.</exception>
    /// <exception cref="OperationCanceledException">The caller cancels before publication.</exception>
    internal static IReadOnlyList<SceneImage> Read(Gr2Object texture, string fallbackName, string? sourceIdentity,
        long maximumRetainedBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(fallbackName);
        if (sourceIdentity is not null) ArgumentException.ThrowIfNullOrWhiteSpace(sourceIdentity);
        if (maximumRetainedBytes is < 0 or > MaximumImageBytes)
            throw new ArgumentOutOfRangeException(nameof(maximumRetainedBytes));
        cancellationToken.ThrowIfCancellationRequested();
        var originalName = ReadFileName(texture);
        var name = string.IsNullOrWhiteSpace(originalName) ? fallbackName : originalName;
        if (name.Length > MaximumLabelCharacters || sourceIdentity?.Length > MaximumLabelCharacters)
            throw new NotSupportedException("Granny 2 texture inspection labels exceed 65,536 characters.");
        var width = Int32(texture, "Width");
        var height = Int32(texture, "Height");
        var encoding = Int32(texture, "Encoding");
        var common = Metadata(texture, originalName, width, height, encoding);
        var rows = new List<(ReadOnlyMemory<byte>? Bytes, int? Image, int? Mip, string? Missing, string Json)>();
        long retainedBytes = 0;
        var metadataCharacters = 0;
        var images = Objects(texture, "Images", out var missingImages);
        if (images is null || images.Count == 0)
            AddRow(null, null, null, null, null, missingImages ?? "The original Images table is empty.");
        else
        {
            RequireCount(images.Count);
            for (var imageOrdinal = 0; imageOrdinal < images.Count; imageOrdinal++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var image = images[imageOrdinal];
                if (image is null)
                {
                    AddRow(imageOrdinal, null, null, null, null, "The original image reference is null.");
                    continue;
                }
                var mips = Objects(image, "MIPLevels", out var missingMips);
                if (mips is null || mips.Count == 0)
                    AddRow(imageOrdinal, null, image, null, null, missingMips ?? "The original MIPLevels table is empty.");
                else
                {
                    RequireCount(mips.Count);
                    for (var mipOrdinal = 0; mipOrdinal < mips.Count; mipOrdinal++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var mip = mips[mipOrdinal];
                        if (mip is null)
                        {
                            AddRow(imageOrdinal, mipOrdinal, image, null, null, "The original mip reference is null.");
                            continue;
                        }
                        var pixelName = Member(mip, "Pixels") is not null ? "Pixels" : "PixelBytes";
                        var pixels = Objects(mip, pixelName, out var missingPixels);
                        if (pixels?.IsPointerArray == true)
                            throw new NotSupportedException("Granny 2 texture inspection cannot represent a pointer array as contiguous pixel bytes.");
                        AddRow(imageOrdinal, mipOrdinal, image, mip, pixels?.ReadRaw(), missingPixels);
                    }
                }
            }
        }

        var result = new List<SceneImage>(rows.Count);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var levelWidth = (row.Mip is null or 0) && width > 0 ? width : null;
            var levelHeight = (row.Mip is null or 0) && height > 0 ? height : null;
            var mipPresence = row.Bytes.HasValue ? SceneTextureMipPresence.Authored : SceneTextureMipPresence.Missing;
            var descriptor = new SceneTextureDescriptor(width: levelWidth, height: levelHeight,
                pixelFormatNamespace: encoding.HasValue ? "awt.gr2.encoding" : null,
                pixelFormatCode: encoding?.ToString(CultureInfo.InvariantCulture),
                mipLevels: row.Mip is { } ordinal
                    ? [new SceneTextureMip(ordinal, mipPresence,
                        levelWidth, levelHeight)] : null,
                layout: "original-image-mip-payload");
            var identity = string.Create(CultureInfo.InvariantCulture, $"texture:{texture.Address.Section}:{texture.Address.Offset}/image:{row.Image}/mip:{row.Mip}");
            var location = sourceIdentity is null ? null : new SceneSourceLocation(sourceIdentity, identity);
            var payload = row.Bytes is { } bytes ? new SceneImagePayload(Container, bytes.Span) : null;
            result.Add(new SceneImage(string.Create(CultureInfo.InvariantCulture, $"{name}.image{row.Image}.mip{row.Mip}"),
                new SceneImageSource(Container, descriptor, payload, location, origin: SceneImageOrigin.SourceReference,
                    missingReason: row.Missing), row.Json));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result.AsReadOnly();

        // Preflight retains borrowed slices and bounded metadata, never owned pixel payloads.
        void AddRow(int? imageOrdinal, int? mipOrdinal, Gr2Object? image, Gr2Object? mip,
            ReadOnlyMemory<byte>? bytes, string? missing)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireCount(rows.Count + 1);
            if ((bytes?.Length ?? 0) > maximumRetainedBytes - retainedBytes)
                throw new NotSupportedException("Granny 2 texture inspection exceeds its remaining encoded-byte budget.");
            retainedBytes += bytes?.Length ?? 0;
            var metadata = (JsonObject)common.DeepClone();
            metadata["imageOrdinal"] = imageOrdinal;
            metadata["mipOrdinal"] = mipOrdinal;
            metadata["imageAddress"] = Address(image?.Address);
            metadata["mipAddress"] = Address(mip?.Address);
            metadata["declaredStride"] = mip is null ? null : Int32(mip, "Stride");
            metadata["strideMember"] = Field(mip, "Stride");
            metadata["mipLevelsMember"] = Field(image, "MIPLevels");
            metadata["pixelsMember"] = Field(mip, "Pixels");
            metadata["pixelBytesMember"] = Field(mip, "PixelBytes");
            metadata["pixelPayloadEmpty"] = bytes.HasValue && bytes.Value.IsEmpty;
            metadata["unsupportedLegacyMipOrdinal"] = mipOrdinal >= SceneTextureDescriptor.MaximumMipLevels;
            metadata["missingReason"] = missing;
            var json = metadata.ToJsonString();
            if (json.Length > SceneNativeState.MaximumPayloadCharacters || json.Length > MaximumMetadataCharacters - metadataCharacters)
                throw new NotSupportedException("Granny 2 texture inspection exceeds a 1 MiB row or 16 MiB aggregate metadata budget.");
            metadataCharacters += json.Length;
            rows.Add((bytes, imageOrdinal, mipOrdinal, missing, json));
        }
    }

    /// <summary>Snapshots declared texture fields without inferring channels, opacity or lower-level dimensions.</summary>
    private static JsonObject Metadata(Gr2Object texture, string? originalName, int? width, int? height, int? encoding)
    {
        var layoutMember = Member(texture, "Layout");
        var layout = layoutMember?.Definition.Type is Gr2MemberType.Inline or Gr2MemberType.Reference or
            Gr2MemberType.VariantReference or Gr2MemberType.EmptyReference ? layoutMember.ReadObject() : null;
        return new JsonObject
        {
            ["textureAddress"] = Address(texture.Address),
            ["originalFileName"] = originalName,
            ["declaredWidth"] = width,
            ["declaredHeight"] = height,
            ["declaredEncoding"] = encoding,
            ["declaredSubFormat"] = Int32(texture, "SubFormat"),
            ["widthMember"] = Field(texture, "Width"),
            ["heightMember"] = Field(texture, "Height"),
            ["encodingMember"] = Field(texture, "Encoding"),
            ["subFormatMember"] = Field(texture, "SubFormat"),
            ["fromFileNameMember"] = Field(texture, "FromFileName"),
            ["imagesMember"] = Field(texture, "Images"),
            ["layoutMember"] = Field(texture, "Layout"),
            ["layoutAddress"] = Address(layout?.Address),
            ["layout"] = layout is null ? null : new JsonObject
            {
                ["bytesPerPixel"] = Int32(layout, "BytesPerPixel"),
                ["shiftForComponent"] = Integers(layout, "ShiftForComponent"),
                ["bitsForComponent"] = Integers(layout, "BitsForComponent"),
                ["bytesPerPixelMember"] = Field(layout, "BytesPerPixel"),
                ["shiftForComponentMember"] = Field(layout, "ShiftForComponent"),
                ["bitsForComponentMember"] = Field(layout, "BitsForComponent")
            }
        };
    }

    /// <summary>Reads the original bounded integer layout vector, leaving absent or unsupported field types explicit.</summary>
    private static JsonArray? Integers(Gr2Object owner, string name)
    {
        var member = Member(owner, name);
        if (member?.Definition.Type != Gr2MemberType.Int32) return null;
        if (member.Definition.ElementCount > MaximumLayoutComponents)
            throw new NotSupportedException("Granny 2 pixel layouts exceed the 256-component inspection limit.");
        var result = new JsonArray();
        for (var index = 0; index < member.Definition.ElementCount; index++)
            result.Add(JsonValue.Create(member.ReadInt32(index)));
        return result;
    }

    /// <summary>Reads verified object-array layouts while distinguishing absent or unsupported declarations.</summary>
    private static Gr2ObjectList? Objects(Gr2Object owner, string name, out string? missing)
    {
        var member = Member(owner, name);
        missing = member is null ? $"The original {name} member is absent." : null;
        if (member is null) return null;
        if (member.Definition.Type is not (Gr2MemberType.ReferenceToArray or Gr2MemberType.ArrayOfReferences or Gr2MemberType.ReferenceToVariantArray))
        {
            missing = $"The original {name} member has unsupported array representation {member.Definition.Type}.";
            return null;
        }
        return member.ReadObjects();
    }

    /// <summary>Reads a declared signed scalar without reinterpreting other reflected field types.</summary>
    private static int? Int32(Gr2Object owner, string name)
    {
        var member = Member(owner, name);
        return member?.Definition.Type == Gr2MemberType.Int32 && member.Definition.ElementCount == 1 ? member.ReadInt32() : null;
    }

    /// <summary>Checks the original single-byte source name before allocating its decoded text.</summary>
    /// <exception cref="InvalidDataException">The string pointer or terminator is invalid.</exception>
    /// <exception cref="NotSupportedException">The original name exceeds its retained-text bound.</exception>
    internal static string? ReadFileName(Gr2Object texture)
    {
        var member = Member(texture, "FromFileName");
        if (member?.Definition.Type != Gr2MemberType.String) return null;
        var file = texture.Tree.File;
        if (file.ReadPointer(member.Address) is not { } address) return null;
        var bytes = file.Sections[address.Section].Data.Span[address.Offset..];
        var end = bytes.IndexOf((byte)0);
        if (end < 0) throw new InvalidDataException("The Granny 2 texture filename has no terminator in its section.");
        if (end > MaximumLabelCharacters)
            throw new NotSupportedException("Granny 2 texture inspection filenames exceed 65,536 characters.");
        return file.ReadString(address);
    }

    /// <summary>Records field presence, type and original schema address even when its value is unsupported.</summary>
    private static JsonObject? Field(Gr2Object? owner, string name)
    {
        var member = owner is null ? null : Member(owner, name);
        if (member is null) return null;
        var result = new JsonObject
        {
            ["type"] = member.Definition.Type.ToString(),
            ["elementCount"] = member.Definition.ElementCount,
            ["address"] = Address(member.Address),
            ["definitionAddress"] = Address(member.Definition.DefinitionAddress)
        };
        if (member.Definition.Type is Gr2MemberType.ReferenceToArray or Gr2MemberType.ArrayOfReferences or Gr2MemberType.ReferenceToVariantArray)
        {
            var array = member.ReadObjects();
            result["count"] = array.Count;
            result["dataAddress"] = Address(array.DataAddress);
            result["pointerArray"] = array.IsPointerArray;
        }
        return result;
    }

    /// <summary>Finds an optional original field with ordinal name matching.</summary>
    private static Gr2ObjectMember? Member(Gr2Object owner, string name) =>
        owner.Type.Members.Any(member => string.Equals(member.Name, name, StringComparison.Ordinal)) ? owner[name] : null;

    /// <summary>Preserves section-relative addresses without claiming they are file byte offsets.</summary>
    private static JsonObject? Address(Gr2Address? address) => address is { } value
        ? new JsonObject { ["section"] = value.Section, ["offset"] = value.Offset } : null;

    /// <summary>Checks the inclusive bound before traversing a table or recording another constituent.</summary>
    private static void RequireCount(int count)
    {
        if (count > MaximumEntries)
            throw new NotSupportedException("Granny 2 texture inspection exceeds its 65,536-constituent limit.");
    }
}
