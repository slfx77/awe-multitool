using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Serialization;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>
///     Reader for a RIFF WAVE payload — the verbatim contents of an OMT <c>Wave</c> chunk.
/// </summary>
/// <remarks>
///     <para>
///         <b>RIFF is little-endian</b>, unlike every other structure in this game. The surrounding OMT
///         container is big-endian, so this is the one reader that must not use
///         <see cref="BinaryIO.BigEndian" />.
///     </para>
///     <para>
///         Beyond <c>fmt </c> and <c>data</c> the corpus carries authoring metadata worth surfacing:
///         <c>smpl</c> loop points on the music, <c>cue </c> markers, and <c>LIST</c>/<c>INFO</c> credits.
///     </para>
/// </remarks>
public sealed class WaveFile
{
    private WaveFile()
    {
    }

    public WaveFormat Format { get; private init; }

    /// <summary>Offset of the <c>data</c> chunk body within the payload.</summary>
    public int DataOffset { get; private init; }

    public int DataLength { get; private init; }

    /// <summary>Declared frame count from a <c>fact</c> chunk, or -1 when absent.</summary>
    public int FactSampleCount { get; private init; } = -1;

    /// <summary>Unambiguous header timing for display, or null when the parsed timing cannot establish a duration.</summary>
    /// <remarks>Computed in the existing metadata pass. Legacy duration, frame-count and JSON fields remain unchanged.</remarks>
    [JsonIgnore]
    public TimeSpan? DisplayDuration { get; private init; }

    public IReadOnlyList<WaveLoop> Loops { get; private init; } = [];

    public IReadOnlyList<WaveCue> Cues { get; private init; } = [];

    /// <summary>
    ///     <c>LIST</c>/<c>INFO</c> tags keyed by their four-character code — <c>ICRD</c> (date),
    ///     <c>IENG</c> (engineer), <c>ISFT</c> (authoring tool), <c>ISBJ</c> (subject).
    /// </summary>
    public IReadOnlyDictionary<string, string> Info { get; private init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Four-character codes of every chunk present, in file order.</summary>
    public IReadOnlyList<string> ChunkOrder { get; private init; } = [];

    /// <summary>
    ///     Legacy playing time. Prefers a positive signed <c>fact</c> count, then the declared byte rate.
    ///     Zero also represents unavailable timing; <see cref="DisplayDuration"/> distinguishes availability for presentation.
    /// </summary>
    public TimeSpan Duration
    {
        get
        {
            if (Format.SampleRate <= 0)
            {
                return TimeSpan.Zero;
            }

            if (FactSampleCount > 0)
            {
                return TimeSpan.FromSeconds((double)FactSampleCount / Format.SampleRate);
            }

            return Format.ByteRate > 0
                ? TimeSpan.FromSeconds((double)DataLength / Format.ByteRate)
                : TimeSpan.Zero;
        }
    }

    /// <summary>Sample frames in the payload, or -1 when the format is not fixed-size.</summary>
    public int FrameCount
    {
        get
        {
            if (FactSampleCount > 0)
            {
                return FactSampleCount;
            }

            return Format.IsPcm && Format.BlockAlign > 0 ? DataLength / Format.BlockAlign : -1;
        }
    }

    public static bool IsWave(ReadOnlySpan<byte> data)
    {
        return data.Length >= 12 &&
               data[..4].SequenceEqual("RIFF"u8) &&
               data.Slice(8, 4).SequenceEqual("WAVE"u8);
    }

    /// <summary>
    ///     Total length declared by the RIFF header, which is 8 bytes less than the file. Used by the
    ///     carver to bound a recovered payload.
    /// </summary>
    public static long DeclaredLength(ReadOnlySpan<byte> data)
    {
        return IsWave(data) ? (long)BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) + 8 : -1;
    }

    /// <summary>Reads the existing RIFF metadata and records optional display timing during the same pass.</summary>
    /// <param name="data">The complete borrowed WAVE payload; parsed objects do not retain its bytes.</param>
    /// <returns>The legacy format, chunk and duration metadata together with separately admitted display timing.</returns>
    /// <exception cref="InvalidDataException">The payload is not WAVE or lacks a readable required format/data chunk.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An invalid chunk extent exceeds the supplied span.</exception>
    public static WaveFile Read(ReadOnlySpan<byte> data) => Read(new BorrowedBinaryReader(data));

    /// <summary>Reads WAVE metadata without loading sample data or unused chunk bodies.</summary>
    /// <param name="borrowedSeekablePayload">A readable, seekable payload beginning at its current position; its remaining length bounds parsing.</param>
    /// <param name="cancellationToken">Cancels metadata reads and table traversal.</param>
    /// <returns>The same metadata as the span parser, with payload-relative signed 32-bit data fields.</returns>
    /// <remarks>The caller retains ownership. The incoming position is restored after success, cancellation or failure.</remarks>
    /// <exception cref="ArgumentException">The stream is not readable and seekable.</exception>
    /// <exception cref="InvalidDataException">The payload is not WAVE or lacks required metadata.</exception>
    /// <exception cref="OverflowException">A data offset exceeds the existing signed 32-bit metadata contract.</exception>
    public static WaveFile Read(Stream borrowedSeekablePayload, CancellationToken cancellationToken = default)
    {
        var reader = new BorrowedBinaryReader(borrowedSeekablePayload, cancellationToken);
        var incomingPosition = borrowedSeekablePayload.Position;
        try
        {
            return Read(reader);
        }
        finally
        {
            borrowedSeekablePayload.Position = incomingPosition;
        }
    }

    /// <summary>Parses the common metadata projection from bounded ranges of either source representation.</summary>
    /// <param name="reader">The borrowed payload accessor; no returned object retains it.</param>
    /// <returns>Legacy fields and separately admitted display timing.</returns>
    internal static WaveFile Read(BorrowedBinaryReader reader)
    {
        reader.CheckCancellation();
        Span<byte> header = stackalloc byte[16];
        if (reader.Length < 12)
            throw new InvalidDataException("Not a RIFF WAVE payload.");
        reader.Read(0, header[..12]);
        if (!IsWave(header[..12]))
            throw new InvalidDataException("Not a RIFF WAVE payload.");

        WaveFormat format = default;
        var dataOffset = -1;
        var dataLength = 0;
        var factCount = -1;
        uint? displayFactFrames = null;
        var formatChunks = 0;
        var dataChunks = 0;
        var factChunks = 0;
        var declaredLength = (long)BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8;
        var displayTimingValid = declaredLength >= 12 && declaredLength <= reader.Length;
        var seenFormat = false;
        var loops = new List<WaveLoop>();
        var cues = new List<WaveCue>();
        var labels = new Dictionary<int, string>();
        var info = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();

        long position = 12;
        while (position + 8 <= reader.Length)
        {
            reader.Read(position, header[..8]);
            var id = Encoding.ASCII.GetString(header[..4]);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            var bodyStart = position + 8;

            if (!IsCompleteBody(bodyStart, size, reader.Length))
            {
                // A final chunk whose declared size overruns the payload means the stream was cut
                // short. Everything already parsed is still good, so stop rather than throw.
                displayTimingValid = false;
                break;
            }

            order.Add(id.TrimEnd());

            // Legacy parsing walks the supplied span. Display timing must belong to the declared
            // parent RIFF chunk, including the word-alignment padding of each timing subchunk.
            if ((id is "fmt " or "data" or "fact") &&
                bodyStart + size + (size & 1) > declaredLength)
                displayTimingValid = false;

            switch (id)
            {
                case "fmt ":
                    reader.Read(bodyStart, header[..Math.Min(size, 16)]);
                    format = ReadFormat(header[..Math.Min(size, 16)]);
                    seenFormat = true;
                    formatChunks++;
                    break;
                case "data":
                    dataOffset = checked((int)bodyStart);
                    dataLength = size;
                    dataChunks++;
                    break;
                case "fact":
                    factChunks++;
                    if (size >= 4)
                    {
                        reader.Read(bodyStart, header[..4]);
                        displayFactFrames = BinaryPrimitives.ReadUInt32LittleEndian(header);
                        factCount = (int)displayFactFrames.Value;
                    }
                    else displayTimingValid = false;
                    break;
                case "smpl":
                    ReadSampleLoops(reader, bodyStart, size, loops);
                    break;
                case "cue ":
                    ReadCuePoints(reader, bodyStart, size, cues);
                    break;
                case "LIST":
                    ReadList(reader, bodyStart, size, info, labels);
                    break;
            }

            // Chunks are word-aligned: an odd body carries a pad byte that is not counted in `size`.
            position = bodyStart + size + (size & 1);
        }

        if (!seenFormat)
        {
            throw new InvalidDataException("RIFF WAVE payload has no 'fmt ' chunk.");
        }

        if (dataOffset < 0)
        {
            throw new InvalidDataException("RIFF WAVE payload has no 'data' chunk.");
        }

        reader.CheckCancellation();
        return new WaveFile
        {
            Format = format,
            DataOffset = dataOffset,
            DataLength = dataLength,
            FactSampleCount = factCount,
            DisplayDuration = WaveDisplayDuration.Resolve(format, dataLength, displayFactFrames,
                displayTimingValid && formatChunks == 1 && dataChunks == 1 && factChunks <= 1 &&
                dataOffset <= declaredLength && dataLength <= declaredLength - dataOffset),
            Loops = loops,
            Cues =
            [
                .. cues.Select(cue =>
                    labels.TryGetValue(cue.Id, out var label) ? cue with { Label = label } : cue)
            ],
            Info = info,
            ChunkOrder = order
        };
    }

    /// <summary>Projects the existing fixed 16-byte format header and preserves unknown tag handling.</summary>
    /// <param name="body">At most the format bytes consumed by the legacy reader.</param>
    /// <returns>The original signed-rate and format fields.</returns>
    private static WaveFormat ReadFormat(ReadOnlySpan<byte> body)
    {
        if (body.Length < 16)
        {
            throw new InvalidDataException($"'fmt ' chunk is {body.Length} bytes, shorter than the 16-byte minimum.");
        }

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(body);
        return new WaveFormat(
            Enum.IsDefined((WaveFormatTag)tag) ? (WaveFormatTag)tag : WaveFormatTag.Unknown,
            BinaryPrimitives.ReadUInt16LittleEndian(body[2..]),
            (int)BinaryPrimitives.ReadUInt32LittleEndian(body[4..]),
            (int)BinaryPrimitives.ReadUInt32LittleEndian(body[8..]),
            BinaryPrimitives.ReadUInt16LittleEndian(body[12..]),
            BinaryPrimitives.ReadUInt16LittleEndian(body[14..]));
    }

    /// <summary>Checks a declared body while retaining the span parser's signed-size and overflowing-slice failure rules.</summary>
    /// <param name="start">The body offset relative to its containing payload.</param>
    /// <param name="size">The legacy signed chunk size.</param>
    /// <param name="length">The containing payload length.</param>
    /// <returns>False for a truncated or negative-sized body.</returns>
    private static bool IsCompleteBody(long start, int size, long length)
    {
        if (size < 0) return false;
        if (size <= length - start) return true;
        if (start <= int.MaxValue && size > int.MaxValue - start)
            throw new ArgumentOutOfRangeException(nameof(size), "The metadata extent exceeds its signed span range.");
        return false;
    }

    /// <summary>Reads only the loop records declared after the 36-byte sample preamble.</summary>
    /// <param name="reader">The borrowed payload accessor.</param>
    /// <param name="start">The sample chunk's body offset.</param>
    /// <param name="length">Its validated declared length.</param>
    /// <param name="loops">The ordered output, retaining duplicate loop records.</param>
    private static void ReadSampleLoops(BorrowedBinaryReader reader, long start, int length, List<WaveLoop> loops)
    {
        if (length < 36) return;
        Span<byte> record = stackalloc byte[24];
        reader.Read(start + 28, record[..4]);
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(record);
        long position = 36;
        for (var i = 0; i < count && position + 24 <= length; i++, position += 24)
        {
            reader.Read(start + position, record);
            loops.Add(new WaveLoop(
                (int)BinaryPrimitives.ReadUInt32LittleEndian(record[8..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(record[12..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(record[4..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(record[20..])));
        }
    }

    /// <summary>Reads complete cue records; labels are resolved after all chunks have been visited.</summary>
    /// <param name="reader">The borrowed payload accessor.</param>
    /// <param name="start">The cue chunk's body offset.</param>
    /// <param name="length">Its validated declared length.</param>
    /// <param name="cues">The ordered cue output, including duplicate identifiers.</param>
    private static void ReadCuePoints(BorrowedBinaryReader reader, long start, int length, List<WaveCue> cues)
    {
        if (length < 4) return;
        Span<byte> record = stackalloc byte[24];
        reader.Read(start, record[..4]);
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(record);
        long position = 4;
        for (var i = 0; i < count && position + 24 <= length; i++, position += 24)
        {
            reader.Read(start + position, record);
            cues.Add(new WaveCue(
                (int)BinaryPrimitives.ReadUInt32LittleEndian(record),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(record[20..]), ""));
        }
    }

    /// <summary>Reads recognized INFO strings and adtl labels while skipping unreported LIST bodies.</summary>
    /// <param name="reader">The borrowed payload accessor.</param>
    /// <param name="bodyStart">The LIST body offset.</param>
    /// <param name="length">The validated LIST length.</param>
    /// <param name="info">The metadata map; later duplicate tags replace earlier values.</param>
    /// <param name="labels">The cue-label map; later duplicate identifiers replace earlier values.</param>
    private static void ReadList(BorrowedBinaryReader reader, long bodyStart, int length,
        Dictionary<string, string> info, Dictionary<int, string> labels)
    {
        if (length < 4) return;
        Span<byte> header = stackalloc byte[8];
        reader.Read(bodyStart, header[..4]);
        var kind = Encoding.ASCII.GetString(header[..4]);
        long position = 4;
        while (position + 8 <= length)
        {
            reader.Read(bodyStart + position, header);
            var id = Encoding.ASCII.GetString(header[..4]);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            var start = position + 8;
            if (!IsCompleteBody(start, size, length)) break;
            if (kind == "INFO")
                info[id.TrimEnd()] = reader.ReadLatin1(bodyStart + start, size, stopAtNull: true, trim: true);
            else if (kind == "adtl" && id == "labl" && size >= 4)
            {
                reader.Read(bodyStart + start, header[..4]);
                var idValue = (int)BinaryPrimitives.ReadUInt32LittleEndian(header);
                labels[idValue] = reader.ReadLatin1(bodyStart + start + 4, size - 4, stopAtNull: true, trim: true);
            }
            position = start + size + (size & 1);
        }
    }
}
