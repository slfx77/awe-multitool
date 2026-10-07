using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks display timing independently of legacy CLI values, decoding and filesystem access.</summary>
public sealed class WaveDisplayDurationTests
{
    private static readonly string[] SerializedAudioInfoFields =
        ["Format", "Duration", "FrameCount", "LoopCount", "CueCount", "CanLoopSeamlessly"];

    /// <summary>Times complete interleaved frames and distinguishes a valid empty sound from unavailable timing.</summary>
    /// <param name="tag">The fixed-size sample representation.</param>
    /// <param name="bits">Bits per sample.</param>
    /// <param name="channels">Interleaved channels per frame.</param>
    /// <param name="bytes">Complete data-body bytes.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="expectedTicks">Independently specified timeline length.</param>
    [Theory]
    [InlineData(WaveFormatTag.Pcm, 16, 2, 1024, 128, 20000000L)]
    [InlineData(WaveFormatTag.IeeeFloat, 32, 2, 64, 8, 10000000L)]
    [InlineData(WaveFormatTag.Pcm, 8, 1, 0, 8000, 0L)]
    public void FixedFrameTimingIncludesKnownZero(WaveFormatTag tag, ushort bits, ushort channels,
        int bytes, int sampleRate, long expectedTicks)
    {
        var wave = WaveFile.Read(WavePcmFixture.Create(new byte[bytes], tag, bits, channels, sampleRate));
        Assert.Equal(TimeSpan.FromTicks(expectedTicks), wave.DisplayDuration);
        Assert.Equal(TimeSpan.FromTicks(expectedTicks), wave.Duration);
    }

    /// <summary>Interprets non-PCM fact counts once per channel, without requiring a declared byte rate or decoding samples.</summary>
    /// <param name="tag">A recognized non-PCM format whose timing is explicitly declared.</param>
    [Theory]
    [InlineData(WaveFormatTag.MpegLayer3)]
    [InlineData(WaveFormatTag.MsAdpcm)]
    [InlineData(WaveFormatTag.ImaAdpcm)]
    [InlineData(WaveFormatTag.ALaw)]
    [InlineData(WaveFormatTag.MuLaw)]
    [InlineData(WaveFormatTag.Extensible)]
    public void FactFramesArePerChannel(WaveFormatTag tag)
    {
        var payload = WavePcmFixture.Create([1, 2, 3, 4], tag, bits: 0, channels: 2,
            sampleRate: 320, blockAlign: 4, byteRate: 0);
        var wave = WaveFile.Read(WaveDisplayDurationFixture.WithFact(payload, 640));
        Assert.Equal(TimeSpan.FromSeconds(2), wave.DisplayDuration);
        Assert.Equal(TimeSpan.FromSeconds(2), wave.Duration);
        Assert.Equal(640, wave.FactSampleCount);
    }

    /// <summary>Does not label the legacy compressed byte-rate estimate as established display timing.</summary>
    /// <param name="tag">A format without an admitted fixed-size frame interpretation.</param>
    [Theory]
    [InlineData(WaveFormatTag.MpegLayer3)]
    [InlineData(WaveFormatTag.MsAdpcm)]
    [InlineData(WaveFormatTag.ImaAdpcm)]
    [InlineData(WaveFormatTag.ALaw)]
    [InlineData(WaveFormatTag.MuLaw)]
    [InlineData(WaveFormatTag.Extensible)]
    public void MissingFactPreservesLegacyEstimateButDisplayIsUnknown(WaveFormatTag tag)
    {
        var wave = WaveFile.Read(WavePcmFixture.Create([1, 2, 3, 4], tag,
            bits: 0, sampleRate: 8000, blockAlign: 1, byteRate: 4));
        Assert.Null(wave.DisplayDuration);
        Assert.Equal(TimeSpan.FromSeconds(1), wave.Duration);
    }

    /// <summary>Accepts a zero fact count only for empty data, and rejects the contradictory positive-count/empty-data case.</summary>
    [Fact]
    public void EmptyCompressedTimingRequiresAnExplicitConsistentFact()
    {
        var empty = WavePcmFixture.Create([], WaveFormatTag.MpegLayer3, bits: 0,
            sampleRate: 8000, blockAlign: 1, byteRate: 0);
        Assert.Null(WaveFile.Read(empty).DisplayDuration);
        Assert.Equal(TimeSpan.Zero, WaveFile.Read(WaveDisplayDurationFixture.WithFact(empty, 0)).DisplayDuration);
        Assert.Null(WaveFile.Read(WaveDisplayDurationFixture.WithFact(empty, 1)).DisplayDuration);
        var nonempty = WavePcmFixture.Create([1], WaveFormatTag.MpegLayer3, bits: 0,
            sampleRate: 8000, blockAlign: 1, byteRate: 0);
        Assert.Null(WaveFile.Read(WaveDisplayDurationFixture.WithFact(nonempty, 0)).DisplayDuration);
    }

    /// <summary>Preserves the original signed fact/legacy duration fields while admitting the full unsigned declaration for display.</summary>
    /// <param name="frames">A frame count above Int32.MaxValue, still valid as a RIFF DWORD.</param>
    /// <param name="legacyFact">The unchanged signed legacy representation.</param>
    /// <param name="expectedTicks">The independent expected display timeline.</param>
    [Theory]
    [InlineData(2147483648L, int.MinValue, 21474836480000L)]
    [InlineData(4294967295L, -1, 42949672950000L)]
    public void UnsignedFactDoesNotOverflowDisplayOrChangeLegacyFields(long frames, int legacyFact, long expectedTicks)
    {
        var payload = WavePcmFixture.Create([1, 2, 3, 4], WaveFormatTag.MpegLayer3,
            bits: 0, sampleRate: 1000, blockAlign: 1, byteRate: 1000);
        var wave = WaveFile.Read(WaveDisplayDurationFixture.WithFact(payload, (uint)frames));
        Assert.Equal(TimeSpan.FromTicks(expectedTicks), wave.DisplayDuration);
        Assert.Equal(legacyFact, wave.FactSampleCount);
        Assert.Equal(-1, wave.FrameCount);
        Assert.Equal(TimeSpan.FromTicks(40000), wave.Duration);
    }

    /// <summary>Rejects invalid timing inputs without allocation proportional to a claimed data size or nonfinite arithmetic.</summary>
    [Fact]
    public void ArithmeticBoundsRemainFiniteAndNegativeMetadataIsUnknown()
    {
        var compressed = new WaveFormat(WaveFormatTag.MpegLayer3, 2, 1, 0, 1, 0);
        Assert.Equal(TimeSpan.FromTicks(42949672950000000L),
            WaveDisplayDuration.Resolve(compressed, 1, uint.MaxValue, true));
        Assert.Null(WaveDisplayDuration.Resolve(compressed, -1, 1, true));
        Assert.Null(WaveDisplayDuration.Resolve(compressed with { SampleRate = 0 }, 1, 1, true));
        Assert.Null(WaveDisplayDuration.Resolve(compressed with { SampleRate = -1 }, 1, 1, true));
        Assert.Null(WaveDisplayDuration.Resolve(compressed with { Channels = 0 }, 1, 1, true));
        Assert.Null(WaveDisplayDuration.Resolve(compressed with { Tag = WaveFormatTag.Unknown }, 1, 1, true));
        Assert.Null(WaveDisplayDuration.Resolve(compressed with { Tag = (WaveFormatTag)0x7777 }, 1, 1, true));
    }

    /// <summary>Declines contradictory fixed-frame declarations instead of displaying a fabricated zero or partial frame.</summary>
    /// <param name="sampleRate">The declared sample rate.</param>
    /// <param name="byteRate">The declared byte rate.</param>
    /// <param name="align">The declared block alignment.</param>
    /// <param name="dataLength">The actual data-body length.</param>
    [Theory]
    [InlineData(0, 4, 4, 4)]
    [InlineData(-1, 4, 4, 4)]
    [InlineData(1, 0, 4, 4)]
    [InlineData(1, -1, 4, 4)]
    [InlineData(1, 4, 0, 4)]
    [InlineData(1, 4, 2, 4)]
    [InlineData(1, 4, 4, 3)]
    [InlineData(1, 8, 4, 4)]
    public void InvalidFixedFrameHeadersStayUnknown(int sampleRate, int byteRate, int align, int dataLength)
    {
        var wave = WaveFile.Read(WavePcmFixture.Create(new byte[dataLength], bits: 16, channels: 2,
            sampleRate: sampleRate, blockAlign: align, byteRate: byteRate));
        Assert.Null(wave.DisplayDuration);
    }

    /// <summary>Declines short, duplicate or truncated timing declarations while preserving the reader's established metadata values.</summary>
    /// <param name="kind">The independent malformed or ambiguous fixture mutation.</param>
    /// <param name="expectedLegacyTicks">The legacy duration that the unchanged reader still calculates.</param>
    [Theory]
    [InlineData("short-fact", 40000L)]
    [InlineData("duplicate-fact", 40000L)]
    [InlineData("duplicate-fmt", 40000L)]
    [InlineData("duplicate-data", 10000L)]
    [InlineData("truncated-chunk", 40000L)]
    [InlineData("riff-too-long", 40000L)]
    [InlineData("riff-too-short", 40000L)]
    public void AmbiguousMetadataDoesNotChangeLegacyParsing(string kind, long expectedLegacyTicks)
    {
        var payload = WavePcmFixture.Create([1, 2, 3, 4]);
        payload = kind switch
        {
            "short-fact" => WaveDisplayDurationFixture.WithChunk(payload, "fact"u8, [0, 0]),
            "duplicate-fact" => WaveDisplayDurationFixture.WithFact(WaveDisplayDurationFixture.WithFact(payload, 4), 4),
            "duplicate-fmt" => WaveDisplayDurationFixture.WithChunk(payload, "fmt "u8, payload.AsSpan(20, 16)),
            "duplicate-data" => WaveDisplayDurationFixture.WithChunk(payload, "data"u8, [1]),
            "truncated-chunk" => WaveDisplayDurationFixture.WithChunk(payload, "fact"u8, [0, 0, 0, 0]),
            _ => payload
        };
        if (kind == "truncated-chunk") BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(payload.Length - 8), 100);
        if (kind == "riff-too-long") BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)payload.Length);
        if (kind == "riff-too-short") BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), 36);
        var wave = WaveFile.Read(payload);
        Assert.Null(wave.DisplayDuration);
        Assert.Equal(TimeSpan.FromTicks(expectedLegacyTicks), wave.Duration);
    }

    /// <summary>Rejects timing chunks wholly or partly outside their declared RIFF parent without changing legacy parsing.</summary>
    /// <param name="timingChunk">The timing declaration appended after the in-parent data chunk.</param>
    /// <param name="includedBytes">Bytes of the appended chunk included in the declared parent, counting its header.</param>
    [Theory]
    [InlineData("fmt ", 0)]
    [InlineData("fmt ", 23)]
    [InlineData("fact", 0)]
    [InlineData("fact", 11)]
    public void TimingChunksMustFitInsideRiffParent(string timingChunk, int includedBytes)
    {
        var payload = WavePcmFixture.Create([1, 2, 3, 4],
            timingChunk == "fmt " ? WaveFormatTag.Pcm : WaveFormatTag.MpegLayer3);
        int timingOffset;
        if (timingChunk == "fmt ")
        {
            var format = payload.AsSpan(20, 16).ToArray();
            payload = WaveDisplayDurationFixture.WithChunk(payload.AsSpan(0, 12).ToArray(), "data"u8, [1, 2, 3, 4]);
            timingOffset = payload.Length;
            payload = WaveDisplayDurationFixture.WithChunk(payload, "fmt "u8, format);
        }
        else
        {
            timingOffset = payload.Length;
            payload = WaveDisplayDurationFixture.WithFact(payload, 4);
        }
        Assert.Equal(TimeSpan.FromTicks(40000), WaveFile.Read(payload).DisplayDuration);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)(timingOffset + includedBytes - 8));
        var outsideParent = WaveFile.Read(payload);
        Assert.Null(outsideParent.DisplayDuration);
        Assert.Equal(TimeSpan.FromTicks(40000), outsideParent.Duration);
        Assert.Equal(timingChunk == "fact" ? 4 : -1, outsideParent.FactSampleCount);
        Assert.Equal(4, outsideParent.DataLength);
    }

    /// <summary>Requires the last timing subchunk's alignment byte to fit inside the parent while retaining legacy data length.</summary>
    [Fact]
    public void TimingChunkPaddingMustFitInsideRiffParent()
    {
        var payload = WavePcmFixture.Create([1, 2, 3]);
        Assert.Equal(TimeSpan.FromTicks(30000), WaveFile.Read(payload).DisplayDuration);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)(payload.Length - 9));
        var outsideParent = WaveFile.Read(payload);
        Assert.Null(outsideParent.DisplayDuration);
        Assert.Equal(TimeSpan.FromTicks(30000), outsideParent.Duration);
        Assert.Equal(3, outsideParent.DataLength);
    }

    /// <summary>Requires a fixed-format fact declaration to agree with the complete data-frame count.</summary>
    [Fact]
    public void PcmFactMustAgreeWithDataExtent()
    {
        var payload = WavePcmFixture.Create([1, 2, 3, 4]);
        Assert.Equal(TimeSpan.FromTicks(40000), WaveFile.Read(WaveDisplayDurationFixture.WithFact(payload, 4)).DisplayDuration);
        var contradictory = WaveFile.Read(WaveDisplayDurationFixture.WithFact(payload, 3));
        Assert.Null(contradictory.DisplayDuration);
        Assert.Equal(TimeSpan.FromTicks(30000), contradictory.Duration);
    }

    /// <summary>Captures display availability in the existing catalog pass and keeps both direct and nested JSON shapes invariant.</summary>
    [Fact]
    public void CatalogCapturesTimingWithoutAddingSerializedFields()
    {
        var payload = WavePcmFixture.Create([]);
        var root = Path.GetFullPath("never-opened-duration-fixtures");
        var reference = AudioCatalog.DescribeLoose(root, Path.Combine(root, "empty.sbv"), payload);
        var info = Assert.IsType<AudioInfo>(reference.Info);
        Assert.Equal(TimeSpan.Zero, info.DisplayDuration);
        Assert.Equal(TimeSpan.Zero, info.Duration);
        Array.Fill(payload, (byte)0xff);
        Assert.Equal(TimeSpan.Zero, info.DisplayDuration);
        var legacy = new AudioInfo(info.Format, info.Duration, info.FrameCount, info.LoopCount, info.CueCount, info.CanLoopSeamlessly);
        var fixtureJson = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        Assert.Equal(JsonSerializer.Serialize(legacy, fixtureJson), JsonSerializer.Serialize(info, fixtureJson));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(reference, fixtureJson));
        Assert.Equal(SerializedAudioInfoFields,
            json.RootElement.GetProperty("Info").EnumerateObject().Select(property => property.Name));
        using var waveJson = JsonDocument.Parse(JsonSerializer.Serialize(WaveFile.Read(WavePcmFixture.Create([])), fixtureJson));
        Assert.False(waveJson.RootElement.TryGetProperty("DisplayDuration", out _));
        Assert.Equal("00:00:00", waveJson.RootElement.GetProperty("Duration").GetString());
    }
}
