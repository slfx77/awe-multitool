// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains original OMT canvases and prepares explicitly derived PNGs for shared model writers.</summary>
/// <remarks>Inspection validates encoded framing without decoding pixels. Conversion uses the existing OMT
/// decoder, whose palette reduction and source-pixel interpretation are recorded separately from original bytes.
/// No PNG is presented as a lossless replacement for the source canvas.</remarks>
public static class OmtModelCanvasBuilder
{
    /// <summary>The maximum retained encoded size of one canvas; enclosing OMT containers are never buffered here.</summary>
    public const int MaximumEncodedBytes = 128 * 1024 * 1024;

    /// <summary>The conservative per-canvas conversion admission, including original copies and encoder buffers.</summary>
    public const long MaximumWorkingBytes = 256L * 1024 * 1024;

    /// <summary>Reads one exact canvas extent while preserving the caller's stream ownership and incoming position.</summary>
    /// <param name="boundedCanvas">A readable, seekable stream whose remaining bytes contain exactly one canvas.</param>
    /// <param name="name">The image's source display name, independent of its identity.</param>
    /// <param name="location">The exact source occurrence and byte location retained by the caller.</param>
    /// <param name="purpose">Inspection retains encoded content; conversion also prepares a PNG.</param>
    /// <param name="cancellationToken">Cancels bounded copying, row processing, encoding, and publication of the result.</param>
    /// <returns>An immutable image owning its original bytes and any explicitly derived PNG.</returns>
    /// <exception cref="InvalidDataException">The canvas is malformed or exceeds an encoded or working-memory bound.</exception>
    /// <exception cref="NotSupportedException">A revision, depth, or conversion palette is unsupported.</exception>
    /// <exception cref="OperationCanceledException">Cancellation prevents a result from being returned.</exception>
    public static SceneImage Read(Stream boundedCanvas, string name, SceneSourceLocation location,
        ModelReadPurpose purpose, CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(boundedCanvas, cancellationToken);
        var incomingPosition = boundedCanvas.Position;
        try { return Read(reader, name, location, purpose, cancellationToken); }
        finally { boundedCanvas.Position = incomingPosition; }
    }

    /// <summary>Reads a borrowed container slice without introducing another source owner or copying neighboring chunks.</summary>
    /// <param name="boundedCanvas">An exact canvas slice; its owner remains responsible for stream position and lifetime.</param>
    /// <param name="name">The source display name.</param>
    /// <param name="location">The original occurrence and byte location.</param>
    /// <param name="purpose">Whether to retain encoded content only or also prepare pixels for conversion.</param>
    /// <param name="cancellationToken">Cancellation checked throughout preparation and after immutable payload construction.</param>
    /// <returns>The independently owned original image and optional derived PNG.</returns>
    internal static SceneImage Read(BorrowedBinaryReader boundedCanvas, string name, SceneSourceLocation location,
        ModelReadPurpose purpose, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(location);
        if (!Enum.IsDefined(purpose)) throw new ArgumentOutOfRangeException(nameof(purpose));
        cancellationToken.ThrowIfCancellationRequested();
        if (boundedCanvas.Length > MaximumEncodedBytes)
            throw new InvalidDataException("The OMT canvas exceeds the 128 MiB encoded-image limit.");
        var encoded = new byte[checked((int)boundedCanvas.Length)];
        for (var position = 0; position < encoded.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(64 * 1024, encoded.Length - position);
            boundedCanvas.Read(position, encoded.AsSpan(position, count));
            position += count;
        }
        // The decoder sees the same bytes that will be retained, even if the borrowed source later changes.
        using var retainedStream = new MemoryStream(encoded, writable: false);
        var retainedReader = new BorrowedBinaryReader(retainedStream, cancellationToken);
        var layout = OmtModelCanvasLayout.Read(retainedReader, purpose != ModelReadPurpose.Inspection, cancellationToken);
        var descriptor = SourceDescriptor(layout);
        SceneImageDerivation? derivation = null;
        if (purpose != ModelReadPurpose.Inspection)
            derivation = Convert(retainedReader, layout, name, encoded.Length, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var original = new SceneImagePayload(layout.Container, encoded, MaximumEncodedBytes);
        cancellationToken.ThrowIfCancellationRequested();
        return new SceneImage(name, new SceneImageSource(layout.Container, descriptor, original, location,
            derivation: derivation, origin: derivation is null ? SceneImageOrigin.SourceReference : SceneImageOrigin.Derived));
    }

    /// <summary>Describes actual source storage without inventing mip levels, an RGB color space, or palette precision.</summary>
    private static SceneTextureDescriptor SourceDescriptor(OmtModelCanvasLayout layout)
    {
        var info = layout.Info;
        var omt = info.Omt!;
        var storage = info.Depth switch
        {
            1 => "index1-msb-first",
            4 => "index4; two indices per byte",
            8 => "index8",
            16 => "argb1555-big-endian",
            _ => "xrgb8888-big-endian"
        };
        return new SceneTextureDescriptor(info.Width, info.Height, depth: 1, arrayLayers: 1, isCube: false,
            pixelFormatNamespace: "OMT canvas depth", pixelFormatCode: info.Depth.ToString(CultureInfo.InvariantCulture),
            bitsPerPixel: info.Depth, channels: info.Depth switch
            { <= 8 => SceneTextureChannels.Indexed, 16 => SceneTextureChannels.Rgba, _ => SceneTextureChannels.Rgb },
            compression: string.Create(CultureInfo.InvariantCulture, $"PackBits; unitBytes={omt.PackUnitSize}"),
            alphaMeaning: info.Transparency == TransparencyKind.None ? SceneAlphaMeaning.Opaque : SceneAlphaMeaning.Unknown,
            layout: string.Create(CultureInfo.InvariantCulture, $"revision={omt.Version}; storage={storage}; top-left; rowBytes={omt.RowBytes}; palette={omt.PaletteKind}; paletteEntries={omt.PaletteEntries}; paletteChannelBits={(omt.PaletteKind == "none" ? "not applicable" : "16")}; alpha={info.Transparency}"));
    }

    /// <summary>Admits memory before pixel allocation and records the existing decoder's explicit RGBA8 derivation.</summary>
    private static SceneImageDerivation Convert(BorrowedBinaryReader reader, OmtModelCanvasLayout layout, string name,
        int originalBytes, CancellationToken cancellationToken)
    {
        var info = layout.Info;
        var omt = info.Omt!;
        if (omt.PaletteEntries > 256)
            throw new NotSupportedException("OMT model conversion supports at most 256 palette entries; inspection retains larger palettes.");
        var workingBytes = EstimateWorkingBytes(info, originalBytes, out var rgbaBytes, out var pngBound);
        if (rgbaBytes > Array.MaxLength || pngBound > Array.MaxLength || workingBytes > MaximumWorkingBytes)
            throw new InvalidDataException("OMT canvas conversion exceeds its 256 MiB working-memory admission before pixel decoding.");
        cancellationToken.ThrowIfCancellationRequested();
        var decoded = OmCvDecoder.Decode(reader, name, out var consumed);
        if (consumed != reader.Length)
            throw new InvalidDataException("The OMT canvas decoder did not consume the exact retained image extent.");
        cancellationToken.ThrowIfCancellationRequested();
        var png = PngExporter.Encode(new DecodedImage(decoded.Width, decoded.Height, decoded.Rgba), cancellationToken);
        if (png.LongLength > pngBound)
            throw new InvalidDataException("The derived OMT canvas PNG exceeds its admitted encoded-output bound.");
        if (png.Length < 33 || !PngExporter.IsPng(png) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) != info.Width ||
            BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20)) != info.Height || png[24] != 8 || png[25] != 6)
            throw new NotSupportedException("The PNG encoder did not produce the admitted RGBA8 representation.");
        cancellationToken.ThrowIfCancellationRequested();
        var payload = new SceneImagePayload("png", png, checked((int)pngBound));
        cancellationToken.ThrowIfCancellationRequested();
        var descriptor = new SceneTextureDescriptor(info.Width, info.Height, depth: 1, arrayLayers: 1, isCube: false,
            pixelFormatNamespace: "PNG", pixelFormatCode: "RGBA8", bitsPerPixel: 32,
            channels: SceneTextureChannels.Rgba, compression: "DEFLATE", alphaMeaning: SceneAlphaMeaning.Straight,
            layout: "row-major");
        return new SceneImageDerivation("awt.omt-canvas-rgba8-png.v1", [], Details(layout, workingBytes),
            "Decoded RGBA8 presentation; original palette precision, packed layout and canvas metadata remain only in the retained original. No lossless source equivalence is claimed.",
            payload, descriptor);
    }

    /// <summary>Measures the existing conservative canvas/PNG workspace from already validated header facts.</summary>
    /// <remarks>Original copies and padded rows are included even for streaming callers. This is a measurement;
    /// each caller retains its existing format limits and decides whether current machine capacity admits it.</remarks>
    internal static long EstimateWorkingBytes(CanvasInfo info, long originalBytes, out long rgbaBytes, out long pngBound)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentOutOfRangeException.ThrowIfNegative(originalBytes);
        if (info.Width <= 0 || info.Height <= 0 || info.Omt is not { RowBytes: > 0 } omt)
            throw new InvalidDataException("Canvas workspace requires valid OMT dimensions and row storage.");
        rgbaBytes = checked((long)info.Width * info.Height * 4);
        pngBound = checked(rgbaBytes + info.Height + rgbaBytes / 128 + 1024 * 1024);
        return checked(2 * originalBytes + (long)omt.RowBytes * info.Height +
            8 * rgbaBytes + 6 * pngBound + 8L * 1024 * 1024);
    }

    /// <summary>Records precision and interpretation decisions without embedding another copy of pixels or original bytes.</summary>
    private static string Details(OmtModelCanvasLayout layout, long workingBytes)
    {
        var info = layout.Info;
        var omt = info.Omt!;
        return new JsonObject
        {
            ["decoder"] = "AweMultitool.OmCvDecoder",
            ["revision"] = omt.Version,
            ["sourceBitsPerPixel"] = info.Depth,
            ["rowBytes"] = omt.RowBytes,
            ["packUnitBytes"] = omt.PackUnitSize,
            ["paletteKind"] = omt.PaletteKind,
            ["paletteEntries"] = omt.PaletteEntries,
            ["paletteReduction"] = omt.PaletteKind == "none" ? "none" : "RGB16 high byte only; low bytes omitted from PNG",
            ["paletteIndexHandling"] = info.Depth > 8 ? "not indexed" :
                "No palette: index-as-gray; present palettes pad entries through 255 with black; palettes of at most two entries override indices 0/1 with white/black",
            ["paletteInverseLookup"] = omt.PaletteKind == "OPa2" ? "4096 original bytes retained; not represented in PNG" : "absent",
            ["sourceColorExpansion"] = info.Depth == 16 ? "RGB5 components shifted left by 3; bit 15 does not provide opacity" : "existing decoder channel values retained",
            ["fourBitOrder"] = info.Depth == 4 ? "low nibble first, matching the existing decoder" : "not applicable",
            ["alphaRule"] = info.Transparency == TransparencyKind.ColorKey ? "whole source pixel equals color key: 0; otherwise 255" : "opaque 255",
            ["colorSpace"] = "unknown; no transfer function applied",
            ["derivedLayout"] = "row-major; top-left; RGBA8; no synthesized mip levels",
            ["sourceOnlyData"] = "attributes, palette description/precision/inverse lookup, padding and packed run layout remain in original bytes",
            ["losslessSourceEquivalent"] = false,
            ["admittedWorkingBytes"] = workingBytes
        }.ToJsonString();
    }
}
