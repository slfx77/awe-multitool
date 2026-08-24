using System.Buffers.Binary;
using System.Text;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Known <c>wFormatTag</c> values; the corpus uses only PCM and one MPEG Layer-3.</summary>
public enum WaveFormatTag
{
    Unknown = 0,
    Pcm = 0x0001,
    MsAdpcm = 0x0002,
    IeeeFloat = 0x0003,
    ALaw = 0x0006,
    MuLaw = 0x0007,
    ImaAdpcm = 0x0011,
    MpegLayer3 = 0x0055,
    Extensible = 0xFFFE,
}

/// <summary>The <c>fmt </c> chunk.</summary>
public readonly record struct WaveFormat(
    WaveFormatTag Tag,
    int Channels,
    int SampleRate,
    int ByteRate,
    int BlockAlign,
    int BitsPerSample)
{
    /// <summary>True when the payload is plain interleaved PCM that any player can render.</summary>
    public bool IsPcm => Tag == WaveFormatTag.Pcm;

    public string Describe() =>
        $"{SampleRate} Hz {Channels}ch " +
        (BitsPerSample > 0 ? $"{BitsPerSample}-bit " : "") +
        (Tag == WaveFormatTag.Unknown ? "tag ?" : Tag.ToString());
}

/// <summary>One <c>smpl</c> loop region, in sample frames.</summary>
public readonly record struct WaveLoop(int Start, int End, int Type, int PlayCount)
{
    /// <summary>Zero means "loop forever", which is how every looping cue in this game is authored.</summary>
    public bool IsInfinite => PlayCount == 0;
}

/// <summary>One <c>cue </c> marker, in sample frames, with its <c>adtl</c> label when present.</summary>
public readonly record struct WaveCue(int Id, int Position, string Label);

/// <summary>
/// Reader for a RIFF WAVE payload — the verbatim contents of an OMT <c>Wave</c> chunk.
/// </summary>
/// <remarks>
/// <para>
/// <b>RIFF is little-endian</b>, unlike every other structure in this game. The surrounding OMT
/// container is big-endian, so this is the one reader that must not use
/// <see cref="BinaryIO.BigEndian"/>.
/// </para>
/// <para>
/// Beyond <c>fmt </c> and <c>data</c> the corpus carries authoring metadata worth surfacing:
/// <c>smpl</c> loop points on the music, <c>cue </c> markers, and <c>LIST</c>/<c>INFO</c> credits.
/// </para>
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

    public IReadOnlyList<WaveLoop> Loops { get; private init; } = [];

    public IReadOnlyList<WaveCue> Cues { get; private init; } = [];

    /// <summary>
    /// <c>LIST</c>/<c>INFO</c> tags keyed by their four-character code — <c>ICRD</c> (date),
    /// <c>IENG</c> (engineer), <c>ISFT</c> (authoring tool), <c>ISBJ</c> (subject).
    /// </summary>
    public IReadOnlyDictionary<string, string> Info { get; private init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Four-character codes of every chunk present, in file order.</summary>
    public IReadOnlyList<string> ChunkOrder { get; private init; } = [];

    /// <summary>
    /// Playing time. Prefers a <c>fact</c> frame count, then the PCM byte rate; a compressed payload
    /// without <c>fact</c> cannot be timed from the header alone and yields <see cref="TimeSpan.Zero"/>.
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

    public static bool IsWave(ReadOnlySpan<byte> data) =>
        data.Length >= 12 &&
        data[..4].SequenceEqual("RIFF"u8) &&
        data.Slice(8, 4).SequenceEqual("WAVE"u8);

    /// <summary>
    /// Total length declared by the RIFF header, which is 8 bytes less than the file. Used by the
    /// carver to bound a recovered payload.
    /// </summary>
    public static long DeclaredLength(ReadOnlySpan<byte> data) =>
        IsWave(data) ? (long)BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) + 8 : -1;

    public static WaveFile Read(ReadOnlySpan<byte> data)
    {
        if (!IsWave(data))
        {
            throw new InvalidDataException("Not a RIFF WAVE payload.");
        }

        WaveFormat format = default;
        var dataOffset = -1;
        var dataLength = 0;
        var factCount = -1;
        var seenFormat = false;
        var loops = new List<WaveLoop>();
        var cues = new List<WaveCue>();
        var labels = new Dictionary<int, string>();
        var info = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();

        var position = 12;
        while (position + 8 <= data.Length)
        {
            var id = Encoding.ASCII.GetString(data.Slice(position, 4));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[(position + 4)..]);
            var bodyStart = position + 8;

            if (size < 0 || bodyStart + size > data.Length)
            {
                // A final chunk whose declared size overruns the payload means the stream was cut
                // short. Everything already parsed is still good, so stop rather than throw.
                break;
            }

            var body = data.Slice(bodyStart, size);
            order.Add(id.TrimEnd());

            switch (id)
            {
                case "fmt ":
                    format = ReadFormat(body);
                    seenFormat = true;
                    break;
                case "data":
                    dataOffset = bodyStart;
                    dataLength = size;
                    break;
                case "fact" when size >= 4:
                    factCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(body);
                    break;
                case "smpl":
                    ReadSampleLoops(body, loops);
                    break;
                case "cue ":
                    ReadCuePoints(body, cues);
                    break;
                case "LIST":
                    ReadList(body, info, labels);
                    break;
                default:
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

        return new WaveFile
        {
            Format = format,
            DataOffset = dataOffset,
            DataLength = dataLength,
            FactSampleCount = factCount,
            Loops = loops,
            Cues = [.. cues.Select(cue =>
                labels.TryGetValue(cue.Id, out var label) ? cue with { Label = label } : cue)],
            Info = info,
            ChunkOrder = order,
        };
    }

    private static WaveFormat ReadFormat(ReadOnlySpan<byte> body)
    {
        if (body.Length < 16)
        {
            throw new InvalidDataException($"'fmt ' chunk is {body.Length} bytes, shorter than the 16-byte minimum.");
        }

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(body);
        return new WaveFormat(
            Tag: Enum.IsDefined((WaveFormatTag)tag) ? (WaveFormatTag)tag : WaveFormatTag.Unknown,
            Channels: BinaryPrimitives.ReadUInt16LittleEndian(body[2..]),
            SampleRate: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[4..]),
            ByteRate: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[8..]),
            BlockAlign: BinaryPrimitives.ReadUInt16LittleEndian(body[12..]),
            BitsPerSample: BinaryPrimitives.ReadUInt16LittleEndian(body[14..]));
    }

    /// <summary>Reads the loop table that follows the 36-byte <c>smpl</c> preamble.</summary>
    private static void ReadSampleLoops(ReadOnlySpan<byte> body, List<WaveLoop> loops)
    {
        if (body.Length < 36)
        {
            return;
        }

        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[28..]);
        var position = 36;
        for (var i = 0; i < count && position + 24 <= body.Length; i++, position += 24)
        {
            loops.Add(new WaveLoop(
                Start: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(position + 8)..]),
                End: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(position + 12)..]),
                Type: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(position + 4)..]),
                PlayCount: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(position + 20)..])));
        }
    }

    /// <summary>Reads <c>cue </c> points; the label arrives separately from an <c>adtl</c> list.</summary>
    private static void ReadCuePoints(ReadOnlySpan<byte> body, List<WaveCue> cues)
    {
        if (body.Length < 4)
        {
            return;
        }

        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(body);
        var position = 4;
        for (var i = 0; i < count && position + 24 <= body.Length; i++, position += 24)
        {
            cues.Add(new WaveCue(
                Id: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[position..]),
                // Byte 20 is the sample offset within the data chunk; byte 4 is a play-order position
                // that is only meaningful for segmented streams.
                Position: (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(position + 20)..]),
                Label: ""));
        }
    }

    /// <summary>Dispatches a <c>LIST</c> by its sub-type: <c>INFO</c> credits or <c>adtl</c> labels.</summary>
    private static void ReadList(
        ReadOnlySpan<byte> body, Dictionary<string, string> info, Dictionary<int, string> labels)
    {
        if (body.Length < 4)
        {
            return;
        }

        var kind = Encoding.ASCII.GetString(body[..4]);
        var position = 4;

        while (position + 8 <= body.Length)
        {
            var id = Encoding.ASCII.GetString(body.Slice(position, 4));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(position + 4)..]);
            var start = position + 8;
            if (size < 0 || start + size > body.Length)
            {
                break;
            }

            var entry = body.Slice(start, size);
            if (kind == "INFO")
            {
                info[id.TrimEnd()] = ReadCString(entry);
            }
            else if (kind == "adtl" && id == "labl" && size >= 4)
            {
                labels[(int)BinaryPrimitives.ReadUInt32LittleEndian(entry)] = ReadCString(entry[4..]);
            }

            position = start + size + (size & 1);
        }
    }

    private static string ReadCString(ReadOnlySpan<byte> body)
    {
        var end = body.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? body : body[..end]).Trim();
    }
}
