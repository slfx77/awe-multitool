using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Archives;

/// <summary>
///     Recovers superseded payloads from the parts of an OMT container the directory no longer references.
/// </summary>
/// <remarks>
///     <para>
///         When the authoring tool deletes a chunk or rewrites one at a different length it releases the old
///         range without clearing it, so the bytes survive in the shipped file. Across this game's 100
///         containers that leaves roughly 7 MB of orphaned data holding assets that were cut or replaced
///         during development.
///     </para>
///     <para>
///         Every candidate is confirmed by running the real decoder for its kind, so a find is a payload that
///         genuinely parses rather than a byte pattern that merely looks like a magic. Recovered payloads are
///         frequently truncated — a later write can reclaim the front of a freed range while leaving its tail —
///         which is why validation, not signature matching, decides what is reported.
///     </para>
/// </remarks>
public static class OmtCarver
{
    /// <summary>Below this a free range cannot hold even a header, so it is not worth scanning.</summary>
    private const int MinimumCandidateLength = 16;

    /// <summary>
    ///     Scans every unreferenced byte of <paramref name="data" /> and returns what decodes, ordered by
    ///     offset.
    /// </summary>
    public static IReadOnlyList<CarvedAsset> Carve(ReadOnlySpan<byte> data) =>
        Carve(new BorrowedBinaryReader(data));

    /// <summary>Scans borrowed OMT free space using fixed buffers rather than loading the container.</summary>
    /// <param name="stream">A readable seekable stream positioned at the container's first byte.</param>
    /// <param name="cancellationToken">Cancels directory, candidate, sample and hash reads.</param>
    /// <returns>The same ordered recoveries, silence and duplicate flags as the span overload.</returns>
    /// <remarks>The stream remains open and its incoming position is restored on every exit.</remarks>
    public static IReadOnlyList<CarvedAsset> Carve(Stream stream, CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(stream, cancellationToken);
        var incomingPosition = stream.Position;
        try { return Carve(reader); }
        finally { stream.Position = incomingPosition; }
    }

    /// <summary>Runs one carving policy for borrowed bytes and streams, retaining only decoded candidates.</summary>
    /// <param name="reader">The bounded container accessor, owned by its caller.</param>
    /// <returns>Validated payload identities sorted by their container-relative offsets.</returns>
    internal static IReadOnlyList<CarvedAsset> Carve(BorrowedBinaryReader reader)
    {
        var directory = OmtFile.ReadCore(reader);
        var found = new List<CarvedAsset>();
        var scanBuffer = new byte[64 * 1024];
        var sampleBuffer = new byte[64 * 1024];
        foreach (var (start, end, origin) in EnumerateUnreferencedRanges(checked((int)reader.Length), directory))
        {
            reader.CheckCancellation();
            ScanRange(reader, start, end, origin, found, scanBuffer, sampleBuffer);
        }
        MarkDuplicatesOfLiveChunks(reader, directory, found, sampleBuffer);
        found.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        reader.CheckCancellation();
        return found;
    }

    /// <summary>Flags byte-identical live chunks using bounded SHA-256 reads only for candidate lengths.</summary>
    /// <param name="reader">The borrowed container.</param>
    /// <param name="directory">Validated live entries.</param>
    /// <param name="found">Recoveries updated with their existing duplicate flag.</param>
    /// <param name="buffer">A reusable fixed-size hashing buffer.</param>
    private static void MarkDuplicatesOfLiveChunks(
        BorrowedBinaryReader reader, OmtDirectory directory, List<CarvedAsset> found, Span<byte> buffer)
    {
        if (found.Count == 0) return;
        var candidateLengths = found.Select(asset => asset.Length).ToHashSet();
        var liveHashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in directory.Entries)
        {
            reader.CheckCancellation();
            if (candidateLengths.Contains((int)entry.Size) &&
                BigEndian.IsRangeWithin(entry.Offset, entry.Size, reader.Length))
                liveHashes.Add(Fingerprint(reader.Slice(entry.Offset, entry.Size), buffer));
        }
        if (liveHashes.Count == 0) return;
        for (var i = 0; i < found.Count; i++)
        {
            reader.CheckCancellation();
            var asset = found[i];
            if (liveHashes.Contains(Fingerprint(reader.Slice(asset.Offset, asset.Length), buffer)))
                found[i] = asset with { IsDuplicate = true };
        }
    }

    /// <summary>Hashes the complete borrowed extent without allocating its payload.</summary>
    /// <param name="reader">The exact candidate or live chunk.</param>
    /// <param name="buffer">Reusable bounded scratch space.</param>
    /// <returns>The existing lowercase SHA-256 identity.</returns>
    private static string Fingerprint(BorrowedBinaryReader reader, Span<byte> buffer)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (long position = 0; position < reader.Length;)
        {
            var count = (int)Math.Min(buffer.Length, reader.Length - position);
            reader.Read(position, buffer[..count]);
            hash.AppendData(buffer[..count]);
            position += count;
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    ///     Merges the free-block list with the gaps left between live chunks. The two overlap heavily but
    ///     neither contains the other: a container can hold released bytes its free list never recorded.
    /// </summary>
    internal static List<(int Start, int End, CarvedOrigin Origin)> EnumerateUnreferencedRanges(
        int fileLength, OmtDirectory directory)
    {
        var covered = new List<(int Start, int End)>(directory.Entries.Count + 2)
        {
            // The 8-byte file header and the directory are structure, not payload.
            (0, 8),
            (directory.DirectoryOffset, Math.Max(directory.DirectoryOffset, directory.DirectoryEnd))
        };

        foreach (var entry in directory.Entries)
        {
            covered.Add(((int)entry.Offset, (int)(entry.Offset + entry.Size)));
        }

        covered.Sort((a, b) => a.Start.CompareTo(b.Start));

        var ranges = new List<(int, int, CarvedOrigin)>();
        var cursor = 0;
        foreach (var (start, end) in covered)
        {
            if (start > cursor)
            {
                ranges.Add((cursor, start, CarvedOrigin.UnreferencedGap));
            }

            cursor = Math.Max(cursor, end);
        }

        if (cursor < fileLength)
        {
            ranges.Add((cursor, fileLength, CarvedOrigin.UnreferencedGap));
        }

        // Free blocks are reported in their own right so the origin is accurate, but a block already
        // inside a computed gap would otherwise be scanned twice and yield duplicate finds.
        var uncovered = directory.FreeBlocks
            .Where(block => !ranges.Any(range => block.Offset >= range.Item1 && block.End <= range.Item2));

        foreach (var block in uncovered)
        {
            ranges.Add((block.Offset, Math.Min(block.End, fileLength), CarvedOrigin.FreeBlock));
        }

        // Relabel any gap that a free block explains, so callers can tell a recorded release from a
        // range that is merely unaccounted for.
        for (var i = 0; i < ranges.Count; i++)
        {
            var (start, end, origin) = ranges[i];
            if (origin == CarvedOrigin.UnreferencedGap &&
                directory.FreeBlocks.Any(b => b.Offset >= start && b.End <= end))
            {
                ranges[i] = (start, end, CarvedOrigin.FreeBlock);
            }
        }

        ranges.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return ranges;
    }

    /// <summary>Scans fixed windows with signature overlap, skipping each decoder's consumed extent.</summary>
    /// <param name="reader">The borrowed container.</param>
    /// <param name="start">Inclusive unreferenced offset.</param>
    /// <param name="end">Exclusive unreferenced limit.</param>
    /// <param name="origin">The existing free-block or gap provenance.</param>
    /// <param name="found">Receives validated recoveries.</param>
    /// <param name="scanBuffer">Fixed scan storage retained across decoder cursor changes.</param>
    /// <param name="sampleBuffer">Separate scratch space for sample validation.</param>
    private static void ScanRange(BorrowedBinaryReader reader, int start, int end, CarvedOrigin origin,
        List<CarvedAsset> found, Span<byte> scanBuffer, Span<byte> sampleBuffer)
    {
        var position = start;
        while (position <= end - MinimumCandidateLength)
        {
            var windowStart = position;
            var count = Math.Min(scanBuffer.Length, end - position);
            reader.Read(position, scanBuffer[..count]);
            // Eleven bytes overlap: a RIFF signature spans twelve bytes. Candidate bounds still
            // use the original range, so parsing cannot consume a neighboring live payload.
            var lastProbe = Math.Min(end - MinimumCandidateLength, windowStart + count - 12);
            while (position <= lastProbe)
            {
                var header = scanBuffer.Slice(position - windowStart, 12);
                CarvedAsset? asset = null;
                if (WaveFile.IsWave(header))
                    asset = TryCarveWave(reader.Slice(position, end - position), header, position, origin, sampleBuffer);
                else if (OmCvDecoder.IsCanvas(header))
                    asset = TryCarveCanvas(reader.Slice(position, end - position), position, origin);
                else if (OmShapeFile.IsShape(header))
                    asset = TryCarveShape(reader.Slice(position, end - position), position, origin);
                if (asset is null) position++;
                else
                {
                    found.Add(asset);
                    position += Math.Max(asset.Length, 1);
                }
            }
        }
    }

    /// <summary>Validates a RIFF candidate and checks sample uniformity without retaining its body.</summary>
    /// <param name="available">Remaining unreferenced extent starting at the candidate.</param>
    /// <param name="header">The already-read RIFF signature and declared size.</param>
    /// <param name="offset">The original container offset.</param>
    /// <param name="origin">Recovery provenance.</param>
    /// <param name="buffer">Bounded sample scratch space.</param>
    /// <returns>A complete sound candidate, or null under the existing malformed-input policy.</returns>
    private static CarvedAsset? TryCarveWave(BorrowedBinaryReader available, ReadOnlySpan<byte> header,
        int offset, CarvedOrigin origin, Span<byte> buffer)
    {
        var declared = WaveFile.DeclaredLength(header);
        if (declared < 12 || declared > available.Length) return null;
        var payload = available.Slice(0, declared);
        try
        {
            var wave = WaveFile.Read(payload);
            if (wave.DataLength <= 0 || wave.Duration <= TimeSpan.Zero) return null;
            var silent = IsUniform(payload.Slice(wave.DataOffset, wave.DataLength), buffer);
            return new CarvedAsset
            {
                Kind = CarvedKind.Wave,
                Origin = origin,
                Offset = offset,
                Length = (int)declared,
                IsSilent = silent,
                Description = $"{wave.Format.Describe()}, {wave.Duration.TotalSeconds:F2}s" +
                              (silent ? ", silent" : "")
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Validates a canvas using its actual decoded extent, including its compressed rows.</summary>
    /// <param name="available">The bounded unreferenced extent.</param>
    /// <param name="offset">Container-relative candidate offset.</param>
    /// <param name="origin">Recovery provenance.</param>
    /// <returns>The existing canvas description and consumed length, or null for malformed pixels.</returns>
    private static CarvedAsset? TryCarveCanvas(BorrowedBinaryReader available, int offset, CarvedOrigin origin)
    {
        try
        {
            var image = OmCvDecoder.Decode(available, "carved", out var consumed);
            return new CarvedAsset
            {
                Kind = CarvedKind.Canvas,
                Origin = origin,
                Offset = offset,
                Length = consumed,
                Description = $"{image.Width}x{image.Height} {image.Depth}bpp"
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>Validates a shape while preserving unsupported revision failures and consumed boundaries.</summary>
    /// <param name="available">The bounded unreferenced extent.</param>
    /// <param name="offset">Container-relative candidate offset.</param>
    /// <param name="origin">Recovery provenance.</param>
    /// <returns>The existing geometry description and extent, or null for a malformed candidate.</returns>
    private static CarvedAsset? TryCarveShape(BorrowedBinaryReader available, int offset, CarvedOrigin origin)
    {
        try
        {
            var shape = OmShapeFile.Parse(available, "carved");
            if (shape.Vertices.Length == 0 || shape.Polygons.Length == 0) return null;
            return new CarvedAsset
            {
                Kind = CarvedKind.Shape,
                Origin = origin,
                Offset = offset,
                Length = shape.BytesConsumed > 0 ? shape.BytesConsumed : checked((int)available.Length),
                Description = $"{shape.Vertices.Length} verts, {shape.Polygons.Length} polys, {shape.TriangleCount} tris"
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException
                                       or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Preserves the existing uniform-byte silence rule across bounded sample reads.</summary>
    /// <param name="body">Exactly the WAVE data chunk.</param>
    /// <param name="buffer">Reusable fixed-size sample storage.</param>
    /// <returns>True if empty or every byte has one value, including 8-bit and 16-bit silence.</returns>
    private static bool IsUniform(BorrowedBinaryReader body, Span<byte> buffer)
    {
        byte first = 0;
        for (long position = 0; position < body.Length;)
        {
            var count = (int)Math.Min(buffer.Length, body.Length - position);
            body.Read(position, buffer[..count]);
            if (position == 0) first = buffer[0];
            if (buffer[..count].ContainsAnyExcept(first)) return false;
            position += count;
        }
        return true;
    }

    /// <summary>Slices the recovered bytes for <paramref name="asset" /> out of its container.</summary>
    public static byte[] GetBytes(ReadOnlySpan<byte> data, CarvedAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (!BigEndian.IsRangeWithin(asset.Offset, asset.Length, data.Length))
        {
            throw new InvalidDataException(
                $"Carved asset at {asset.Offset} spans {asset.Length} bytes, past the {data.Length}-byte container.");
        }

        return data.Slice(asset.Offset, asset.Length).ToArray();
    }
}