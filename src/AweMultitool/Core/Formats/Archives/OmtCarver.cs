using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Archives;

/// <summary>What a carved payload turned out to be.</summary>
public enum CarvedKind
{
    Wave,
    Canvas,
    Shape,
}

/// <summary>Where in the container an orphaned payload was found.</summary>
public enum CarvedOrigin
{
    /// <summary>Inside a range the directory's own free-block list names.</summary>
    FreeBlock,

    /// <summary>Inside a gap that no live chunk, the header, or the directory covers.</summary>
    UnreferencedGap,
}

/// <summary>One recovered payload, validated by the decoder for its kind.</summary>
public sealed record CarvedAsset
{
    public required CarvedKind Kind { get; init; }

    public required CarvedOrigin Origin { get; init; }

    /// <summary>Absolute offset within the container.</summary>
    public required int Offset { get; init; }

    /// <summary>Length as reported by the payload's own decoder.</summary>
    public required int Length { get; init; }

    /// <summary>Human-readable summary — geometry for a canvas, format and duration for a wave.</summary>
    public required string Description { get; init; }

    /// <summary>
    /// True when the payload decodes perfectly but carries no signal — a wave of pure silence.
    /// </summary>
    /// <remarks>
    /// The authoring tool leaves behind runs of identical empty buffers, which are structurally valid
    /// and completely uninteresting. They are reported separately so a recovery run is not buried in
    /// them, but they are not hidden outright: a silent buffer where a sound is expected is itself a
    /// finding.
    /// </remarks>
    public bool IsSilent { get; init; }

    /// <summary>
    /// True when these exact bytes also exist as a live chunk in the same container.
    /// </summary>
    /// <remarks>
    /// Rewriting a chunk often relocates it and frees the original range without altering the content,
    /// so the freed copy is identical to the one still in the directory. Such a find is a stale copy,
    /// not a recovery — counting it as recovered content overstates what was found, which for this
    /// corpus is the difference between 35 recovered sounds and 5.
    /// </remarks>
    public bool IsDuplicate { get; init; }

    /// <summary>True when the find is content that exists nowhere else in the container.</summary>
    public bool IsUnique => !IsDuplicate && !IsSilent;

    /// <summary>Extension for the recovered bytes, chosen so the file opens in an ordinary viewer.</summary>
    public string Extension => Kind switch
    {
        CarvedKind.Wave => ".wav",
        CarvedKind.Canvas => ".png",
        _ => ".bin",
    };

    /// <summary>Stable name derived from the find site, since a free block carries no chunk name.</summary>
    public string SuggestedName => $"{Kind.ToString().ToLowerInvariant()}_{Offset:x8}";

    public override string ToString() => $"{SuggestedName} ({Description})";
}

/// <summary>
/// Recovers superseded payloads from the parts of an OMT container the directory no longer references.
/// </summary>
/// <remarks>
/// <para>
/// When the authoring tool deletes a chunk or rewrites one at a different length it releases the old
/// range without clearing it, so the bytes survive in the shipped file. Across this game's 100
/// containers that leaves roughly 7 MB of orphaned data holding assets that were cut or replaced
/// during development.
/// </para>
/// <para>
/// Every candidate is confirmed by running the real decoder for its kind, so a find is a payload that
/// genuinely parses rather than a byte pattern that merely looks like a magic. Recovered payloads are
/// frequently truncated — a later write can reclaim the front of a freed range while leaving its tail —
/// which is why validation, not signature matching, decides what is reported.
/// </para>
/// </remarks>
public static class OmtCarver
{
    /// <summary>Below this a free range cannot hold even a header, so it is not worth scanning.</summary>
    private const int MinimumCandidateLength = 16;

    /// <summary>
    /// Scans every unreferenced byte of <paramref name="data"/> and returns what decodes, ordered by
    /// offset.
    /// </summary>
    public static IReadOnlyList<CarvedAsset> Carve(ReadOnlySpan<byte> data)
    {
        var directory = OmtFile.Read(data);
        var found = new List<CarvedAsset>();

        foreach (var (start, end, origin) in EnumerateUnreferencedRanges(data.Length, directory))
        {
            ScanRange(data, start, end, origin, found);
        }

        MarkDuplicatesOfLiveChunks(data, directory, found);
        found.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return found;
    }

    /// <summary>
    /// Flags finds whose bytes match a live chunk exactly. Only lengths that some find actually has are
    /// hashed, so a container with no candidates of a given size costs nothing.
    /// </summary>
    private static void MarkDuplicatesOfLiveChunks(
        ReadOnlySpan<byte> data, OmtDirectory directory, List<CarvedAsset> found)
    {
        if (found.Count == 0)
        {
            return;
        }

        var candidateLengths = found.Select(asset => asset.Length).ToHashSet();
        var liveHashes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in directory.Entries)
        {
            if (candidateLengths.Contains((int)entry.Size) &&
                BigEndian.IsRangeWithin(entry.Offset, entry.Size, data.Length))
            {
                liveHashes.Add(Fingerprint(data.Slice((int)entry.Offset, (int)entry.Size)));
            }
        }

        if (liveHashes.Count == 0)
        {
            return;
        }

        for (var i = 0; i < found.Count; i++)
        {
            var asset = found[i];
            if (liveHashes.Contains(Fingerprint(data.Slice(asset.Offset, asset.Length))))
            {
                found[i] = asset with { IsDuplicate = true };
            }
        }
    }

    private static string Fingerprint(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>
    /// Merges the free-block list with the gaps left between live chunks. The two overlap heavily but
    /// neither contains the other: a container can hold released bytes its free list never recorded.
    /// </summary>
    internal static List<(int Start, int End, CarvedOrigin Origin)> EnumerateUnreferencedRanges(
        int fileLength, OmtDirectory directory)
    {
        var covered = new List<(int Start, int End)>(directory.Entries.Count + 2)
        {
            // The 8-byte file header and the directory are structure, not payload.
            (0, 8),
            (directory.DirectoryOffset, Math.Max(directory.DirectoryOffset, directory.DirectoryEnd)),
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

    /// <summary>
    /// Walks a range looking for payload magics, skipping past whatever each confirmed find consumed.
    /// </summary>
    private static void ScanRange(
        ReadOnlySpan<byte> data, int start, int end, CarvedOrigin origin, List<CarvedAsset> found)
    {
        if (end - start < MinimumCandidateLength)
        {
            return;
        }

        var position = start;
        while (position + MinimumCandidateLength <= end)
        {
            // A payload may begin anywhere in the range: a later write can reclaim the front of a
            // freed block, leaving the previous occupant's body without its header.
            var asset = TryCarveAt(data, position, end, origin);
            if (asset is null)
            {
                position++;
                continue;
            }

            found.Add(asset);
            position += Math.Max(asset.Length, 1);
        }
    }

    private static CarvedAsset? TryCarveAt(
        ReadOnlySpan<byte> data, int offset, int limit, CarvedOrigin origin)
    {
        var available = data[offset..limit];

        if (WaveFile.IsWave(available))
        {
            return TryCarveWave(available, offset, origin);
        }

        if (OmCvDecoder.IsCanvas(available))
        {
            return TryCarveCanvas(available, offset, origin);
        }

        if (OmShapeFile.IsShape(available))
        {
            return TryCarveShape(available, offset, limit - offset, origin);
        }

        return null;
    }

    private static CarvedAsset? TryCarveWave(
        ReadOnlySpan<byte> available, int offset, CarvedOrigin origin)
    {
        var declared = WaveFile.DeclaredLength(available);
        if (declared < 12 || declared > available.Length)
        {
            return null;
        }

        var payload = available[..(int)declared];
        try
        {
            var wave = WaveFile.Read(payload);

            // A header alone proves nothing; require the audio body to be present and non-trivial.
            if (wave.DataLength <= 0 || wave.Duration <= TimeSpan.Zero)
            {
                return null;
            }

            var body = payload.Slice(wave.DataOffset, wave.DataLength);
            var silent = IsUniform(body);

            return new CarvedAsset
            {
                Kind = CarvedKind.Wave,
                Origin = origin,
                Offset = offset,
                Length = (int)declared,
                IsSilent = silent,
                Description = $"{wave.Format.Describe()}, {wave.Duration.TotalSeconds:F2}s" +
                    (silent ? ", silent" : ""),
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static CarvedAsset? TryCarveCanvas(
        ReadOnlySpan<byte> available, int offset, CarvedOrigin origin)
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
                Description = $"{image.Width}x{image.Height} {image.Depth}bpp",
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static CarvedAsset? TryCarveShape(
        ReadOnlySpan<byte> available, int offset, int span, CarvedOrigin origin)
    {
        try
        {
            var shape = OmShapeFile.Parse(available, "carved");
            if (shape.Vertices.Length == 0 || shape.Polygons.Length == 0)
            {
                return null;
            }

            return new CarvedAsset
            {
                Kind = CarvedKind.Shape,
                Origin = origin,
                Offset = offset,
                Length = shape.BytesConsumed > 0 ? shape.BytesConsumed : span,
                Description =
                    $"{shape.Vertices.Length} verts, {shape.Polygons.Length} polys, {shape.TriangleCount} tris",
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException
                                      or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when every byte is the same value. Silence is 0x00 at 16-bit and 0x80 at 8-bit, so testing
    /// for a uniform byte covers both without needing to know the sample width.
    /// </summary>
    private static bool IsUniform(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
        {
            return true;
        }

        return !body.ContainsAnyExcept(body[0]);
    }

    /// <summary>Slices the recovered bytes for <paramref name="asset"/> out of its container.</summary>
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
