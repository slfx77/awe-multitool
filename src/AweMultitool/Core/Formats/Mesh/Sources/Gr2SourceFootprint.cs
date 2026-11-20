// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Captures one original occurrence's bounded encoded and declared expanded sizes before memory admission.</summary>
/// <remarks>This header observation does not replace the full container validation performed by the reader.</remarks>
internal sealed class Gr2SourceFootprint(ModelSourceItem item, int encodedBytes, int expandedBytes,
    long decoderWorkingBytes, int headerBytes, byte[] headerDigest)
{
    private const int MinimumHeaderBytes = 0x58;
    private const int MaximumHeaderBytes = 64 * 1024;
    private readonly byte[] _headerDigest = [.. headerDigest];

    /// <summary>The complete encoded extent that the admitted reader must enforce.</summary>
    internal int EncodedBytes { get; } = encodedBytes;

    /// <summary>The complete sum of declared section expansions, enforced before decompression.</summary>
    internal int ExpandedBytes { get; } = expandedBytes;

    /// <summary>Largest temporary codec workspace of any sequential section decode, excluding its retained expansion.</summary>
    internal long DecoderWorkingBytes { get; } = decoderWorkingBytes;

    /// <summary>Reads only a complete bounded header; the existing cache retains every opened cursor for retryable cleanup.</summary>
    /// <returns>Null for an unknown extent, unsupported format or oversized header, retaining conservative admission.</returns>
    internal static async Task<Gr2SourceFootprint?> TryReadAsync(ModelSourceItem item, AseModelReadCache cache,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (item.Length is not { } length || length < MinimumHeaderBytes || length > GrannyModelLoader.MaximumSourceBytes)
            return null;
        var input = await item.OpenReadAsync(token).ConfigureAwait(false);
        cache.RetainPreflightInput(input);
        if (input.CanSeek && input.Length != length)
            throw new IOException("The Granny source length changed before memory admission.");
        var prefix = new byte[MinimumHeaderBytes];
        await input.ReadExactlyAsync(prefix, token).ConfigureAwait(false);
        if (!Gr2Container.IsGranny2(prefix) || Word(prefix, 0x14) != 0 || Word(prefix, 0x20) != 6)
            return null;
        if (Word(prefix, 0x24) != length)
            throw new InvalidDataException("The Granny declared encoded size differs from its original occurrence.");
        var headerLength = Word(prefix, 0x10);
        var sectionStart = 32L + Word(prefix, 0x2c);
        var sectionCount = Word(prefix, 0x30);
        if (headerLength < MinimumHeaderBytes || headerLength > length || sectionStart < MinimumHeaderBytes ||
            sectionStart + 44L * sectionCount != headerLength)
            throw new InvalidDataException("The Granny section table is outside its complete declared header.");
        if (headerLength > MaximumHeaderBytes) return null;
        var header = new byte[checked((int)headerLength)];
        prefix.CopyTo(header, 0);
        await input.ReadExactlyAsync(header.AsMemory(prefix.Length), token).ConfigureAwait(false);
        Gr2Container.ValidateSectionLayout(header, checked((int)sectionStart), checked((int)sectionCount),
            checked((int)length), item.Reference.Path);
        long expanded = 0;
        long decoderWorking = 0;
        for (var index = 0; index < sectionCount; index++)
        {
            token.ThrowIfCancellationRequested();
            var offset = checked((int)(sectionStart + 44L * index));
            var compression = Word(header, offset);
            var dataOffset = Word(header, offset + 4);
            var stored = Word(header, offset + 8);
            var unpacked = Word(header, offset + 12);
            if (compression > (uint)Gr2Compression.Oodle1) return null;
            if ((long)dataOffset + stored > length || compression == 0 && stored != unpacked)
                throw new InvalidDataException("The Granny section extent is inconsistent with its original occurrence.");
            expanded += unpacked;
            if (expanded > GrannyModelSourceRead.MaximumExpandedBytes)
                throw new NotSupportedException("Granny 2 expanded sections exceed 512 MiB.");
            var working = (Gr2Compression)compression switch
            {
                Gr2Compression.Oodle0 => Gr2Oodle0Decoder.EstimateWorkingBytes(unpacked,
                    Word(header, offset + 20), Word(header, offset + 24)),
                Gr2Compression.Oodle1 => Gr2Oodle1Decoder.EstimateWorkingBytes(stored, unpacked),
                _ => 0L
            };
            decoderWorking = Math.Max(decoderWorking, working);
        }
        return new Gr2SourceFootprint(item, checked((int)length), checked((int)expanded), decoderWorking, header.Length,
            SHA256.HashData(header));
    }

    /// <summary>Rejects substituted occurrences and source objects before an admitted payload is opened or allocated.</summary>
    internal void ValidateIdentity(ModelSourceItem actual)
    {
        if (!ReferenceEquals(item.Source, actual.Source) || item.Reference != actual.Reference || actual.Length != EncodedBytes)
            throw new IOException("The Granny occurrence changed after memory admission.");
    }

    /// <summary>Rejects encoded growth, truncation or changed expansion declarations before parsing any compressed section.</summary>
    internal void ValidateBytes(byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.Length != EncodedBytes || bytes.Length < headerBytes ||
            !SHA256.HashData(bytes.AsSpan(0, headerBytes)).AsSpan().SequenceEqual(_headerDigest))
            throw new IOException("The Granny encoded extent or section header changed after memory admission.");
    }

    /// <summary>Reads one word from the already bounded little-endian header.</summary>
    private static uint Word(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
}
