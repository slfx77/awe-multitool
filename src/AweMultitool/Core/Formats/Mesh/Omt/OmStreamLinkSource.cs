// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Retains an OMT database link's original flag, four-byte type and signed identity without resolving it.</summary>
public sealed class OmStreamLinkSource
{
    /// <summary>Retains exact link fields, distinguishing an absent target from a filled negative chunk ID.</summary>
    public OmStreamLinkSource(ushort filledFlag, uint? chunkTypeCode, int? chunkId)
    {
        if ((filledFlag != 0) != chunkTypeCode.HasValue || chunkTypeCode.HasValue != chunkId.HasValue)
            throw new ArgumentException("A filled stream link requires both original target fields.");
        FilledFlag = filledFlag;
        ChunkTypeCode = chunkTypeCode;
        ChunkId = chunkId;
    }

    /// <summary>The original 16-bit flag, including noncanonical nonzero values.</summary>
    public ushort FilledFlag { get; }
    /// <summary>The exact four-byte big-endian type value, absent for an unfilled link.</summary>
    public uint? ChunkTypeCode { get; }
    /// <summary>The original signed database identity; it is not an array index.</summary>
    public int? ChunkId { get; }
    /// <summary>The exact four Latin-1 type characters, without trimming or case normalization.</summary>
    public string? ChunkType => ChunkTypeCode is { } value
        ? new string([(char)(value >> 24), (char)((value >> 16) & 255), (char)((value >> 8) & 255), (char)(value & 255)])
        : null;

    /// <summary>Reads one bounded link while retaining ownership of every stream with the caller.</summary>
    internal static OmStreamLinkSource Read(BorrowedBinaryReader payload, ref int offset, string name,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        payload.CheckCancellation();
        if (offset < 0 || offset > payload.Length - 2)
            throw new InvalidDataException($"'{name}': stream-link flag is truncated.");
        Span<byte> bytes = stackalloc byte[8];
        payload.Read(offset, bytes[..2]);
        var filled = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        offset = checked(offset + 2);
        if (filled == 0) return new(filled, null, null);
        if (offset > payload.Length - 8)
            throw new InvalidDataException($"'{name}': stream-link target is truncated.");
        cancellationToken.ThrowIfCancellationRequested();
        payload.Read(offset, bytes);
        offset = checked(offset + 8);
        return new(filled, BinaryPrimitives.ReadUInt32BigEndian(bytes), BinaryPrimitives.ReadInt32BigEndian(bytes[4..]));
    }
}
