// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Validates one complete encoded canvas without allocating a palette or unpacked pixels.</summary>
internal sealed class OmtModelCanvasLayout
{
    /// <summary>Retains the existing decoder's header facts and exact encoded signature.</summary>
    private OmtModelCanvasLayout(CanvasInfo info, string container)
    {
        Info = info;
        Container = container;
    }

    internal CanvasInfo Info { get; }
    internal string Container { get; }

    /// <summary>Checks supported header declarations and the exact extent of every framed scanline.</summary>
    /// <param name="reader">One bounded canvas, with no enclosing container or trailing bytes.</param>
    /// <param name="validateRuns">Whether to validate compressed run counts as well as row framing; neither path creates pixels.</param>
    /// <param name="cancellationToken">Cancels between rows and compressed runs.</param>
    /// <returns>The original metadata used by inspection and conversion.</returns>
    /// <exception cref="InvalidDataException">A declaration or encoded extent is inconsistent.</exception>
    /// <exception cref="NotSupportedException">The canvas revision or storage depth is not supported.</exception>
    internal static OmtModelCanvasLayout Read(BorrowedBinaryReader reader, bool validateRuns,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OmCvDecoder.TryReadInfo(reader, out var info) || info.Omt is not { } omt)
            throw new InvalidDataException("The OMT canvas header is malformed or truncated.");
        if (omt.Version is not (0 or 1))
            throw new NotSupportedException($"OMT canvas revision {omt.Version} is not supported by the model reader.");
        if (info.Depth is not (1 or 4 or 8 or 16 or 32))
            throw new NotSupportedException($"OMT canvas depth {info.Depth} is not supported by the model reader.");
        var minimumRow = ((long)info.Width * info.Depth + 7) / 8;
        if (omt.RowBytes < minimumRow || omt.RowBytes % omt.PackUnitSize != 0)
            throw new InvalidDataException("The OMT canvas row stride cannot contain its declared pixels or pack units.");

        var position = 24;
        if (omt.Version == 0) position += 6;
        else if (info.Transparency == TransparencyKind.ColorKey) position += 4;
        position += 2; // The existing header parser already validated the palette flag.
        if (omt.PaletteKind != "none")
        {
            position += 4;
            _ = OmtFile.ReadOmString(reader, ref position, decodeText: false);
            position = checked(position + 4 + checked(omt.PaletteEntries * 6));
            if (omt.PaletteKind == "OPa2") position = checked(position + 4096);
        }
        var bufferBytes = ReadUInt32(reader, position);
        position += 4;
        if (position + (long)bufferBytes != reader.Length)
            throw new InvalidDataException("The OMT canvas pixel buffer must end at the exact chunk boundary.");

        for (var row = 0; row < info.Height; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (position > reader.Length - 2)
                throw new InvalidDataException("An OMT canvas scanline header exceeds the declared pixel buffer.");
            var packedBytes = unchecked((short)ReadUInt16(reader, position));
            position += 2;
            if (packedBytes <= 0 || packedBytes % omt.PackUnitSize != 0 || packedBytes > reader.Length - position)
                throw new InvalidDataException("An OMT canvas scanline has an invalid packed extent or unit alignment.");
            if (validateRuns)
                ValidateRuns(reader, position, packedBytes, omt.RowBytes, omt.PackUnitSize, cancellationToken);
            position += packedBytes;
        }
        if (position != reader.Length)
            throw new InvalidDataException("The OMT canvas has bytes outside its declared scanlines.");
        Span<byte> magic = stackalloc byte[4];
        reader.Read(0, magic);
        return new(info, magic.SequenceEqual("OmCv"u8) ? "OmCv" : "OmMC");
    }

    /// <summary>Validates the existing decoder's run accounting without copying literal pixels or expanding repeats.</summary>
    /// <param name="reader">The borrowed encoded canvas.</param>
    /// <param name="position">The first encoded unit in the row.</param>
    /// <param name="packedBytes">The complete declared encoded row length.</param>
    /// <param name="rowBytes">The exact expected decoded row length, including padding.</param>
    /// <param name="unitSize">The admitted one-, two-, or four-byte pack unit.</param>
    /// <param name="cancellationToken">Cancels between encoded runs.</param>
    /// <remarks>Trailing units are rejected: the current decoder stops as soon as the destination row is full.</remarks>
    private static void ValidateRuns(BorrowedBinaryReader reader, int position, int packedBytes, int rowBytes,
        int unitSize, CancellationToken cancellationToken)
    {
        var remainingSource = packedBytes / unitSize;
        var remainingDestination = rowBytes / unitSize;
        Span<byte> controlBytes = stackalloc byte[4];
        while (remainingDestination > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (--remainingSource < 0) throw new InvalidDataException("An OMT canvas run exceeds its packed row.");
            reader.Read(position, controlBytes[..unitSize]);
            position += unitSize;
            int control = unitSize == 1 ? (sbyte)controlBytes[0] : BinaryPrimitives.ReadInt16LittleEndian(controlBytes);
            if (control == -128) continue;
            var outputUnits = control >= 0 ? control + 1 : 1 - control;
            var inputUnits = control >= 0 ? outputUnits : 1;
            if (inputUnits > remainingSource || outputUnits > remainingDestination)
                throw new InvalidDataException("An OMT canvas run exceeds its declared input or output row.");
            remainingSource -= inputUnits;
            remainingDestination -= outputUnits;
            position += inputUnits * unitSize;
        }
        if (remainingSource != 0)
            throw new InvalidDataException("An OMT canvas packed row contains unconsumed units.");
    }

    /// <summary>Reads one big-endian field without retaining another buffer.</summary>
    private static ushort ReadUInt16(BorrowedBinaryReader reader, int position)
    {
        Span<byte> bytes = stackalloc byte[2];
        reader.Read(position, bytes);
        return BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    /// <summary>Reads one big-endian field without interpreting unsigned sizes as negative lengths.</summary>
    private static uint ReadUInt32(BorrowedBinaryReader reader, int position)
    {
        Span<byte> bytes = stackalloc byte[4];
        reader.Read(position, bytes);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }
}
