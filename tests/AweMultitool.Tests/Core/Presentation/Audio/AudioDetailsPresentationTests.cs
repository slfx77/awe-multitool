using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Audio;
using AweMultitool.Tests.Core.Formats.Audio;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Media;

namespace AweMultitool.Tests.Core.Presentation.Audio;

/// <summary>Checks Audio's actual portable details adapter with parsed RIFF metadata and the embedded language catalog.</summary>
public sealed class AudioDetailsPresentationTests
{
    private static readonly string[] SectionHeadings = ["Loop", "Markers", "Credits"];

    /// <summary>Known zero remains a duration, while missing compressed timing is explicitly unknown despite its legacy estimate.</summary>
    /// <param name="kind">The independently encoded timing case.</param>
    /// <param name="expected">The displayed duration expected from admitted timing.</param>
    [Theory]
    [InlineData("pcm", "2.00s")]
    [InlineData("empty", "0.00s")]
    [InlineData("compressed-unknown", "Unknown")]
    [InlineData("compressed-fact", "2.00s")]
    public void DurationUsesKnownMetadataAndPreservesValidZero(string kind, string expected)
    {
        var payload = kind switch
        {
            "pcm" => WavePcmFixture.Create([1, 2, 3, 4], sampleRate: 2),
            "empty" => WavePcmFixture.Create([], sampleRate: 2),
            _ => WavePcmFixture.Create([1, 2, 3, 4], WaveFormatTag.MpegLayer3,
                bits: 0, sampleRate: 2, blockAlign: 1, byteRate: 4)
        };
        if (kind == "compressed-fact") payload = WaveDisplayDurationFixture.WithFact(payload, 4);
        var wave = WaveFile.Read(payload);
        var document = AudioDetailsPresentation.Create(Reference(payload), wave, new object(), 3);

        Assert.Equal(expected, Values(document.Facts)["Duration"]);
        Assert.Empty(document.Sections);
        if (kind == "compressed-unknown")
        {
            Assert.Null(wave.DisplayDuration);
            Assert.Equal(TimeSpan.FromSeconds(1), wave.Duration);
        }
        if (kind == "empty") Assert.Equal(TimeSpan.Zero, wave.DisplayDuration);
    }

    /// <summary>The original fact fields retain source paths, occurrence numbers, complete format metadata and chunk order.</summary>
    /// <param name="origin">The provenance that selects a file or container label.</param>
    /// <param name="originLabel">The original descriptive provenance wording.</param>
    [Theory]
    [InlineData(AudioOrigin.LiveChunk, "live chunk")]
    [InlineData(AudioOrigin.Recovered, "recovered from free space")]
    [InlineData(AudioOrigin.LooseFile, "loose file")]
    public void OriginalFactsAndSourceValuesAreRetained(AudioOrigin origin, string originLabel)
    {
        var payload = WavePcmFixture.Create(new byte[2400], bits: 16, channels: 2, sampleRate: 300);
        var reference = Reference(payload, origin) with { ChunkId = origin == AudioOrigin.LiveChunk ? 417 : -1 };
        var document = AudioDetailsPresentation.Create(reference, WaveFile.Read(payload), new object(), 1);
        var facts = Values(document.Facts);

        Assert.Equal(reference.Name, document.Title.Resolve(Strings()));
        Assert.Equal(originLabel, facts["Source"]);
        Assert.Equal(origin == AudioOrigin.LooseFile ? reference.RelativePath : Path.GetFileName(reference.SourcePath),
            facts[origin == AudioOrigin.LooseFile ? "File" : "Container"]);
        Assert.Equal("300 Hz 2ch 16-bit Pcm", facts["Format"]);
        Assert.Equal("2.00s", facts["Duration"]);
        Assert.Equal("600", facts["Frames"]);
        Assert.Equal(payload.Length.ToString("N0", CultureInfo.GetCultureInfo("en-US")), facts["Chunk bytes"]);
        Assert.Equal("fmt, data", facts["Chunks"]);
        if (origin == AudioOrigin.LiveChunk) Assert.Equal("417", facts["Chunk id"]);
        else Assert.DoesNotContain("Chunk id", facts.Keys);
    }

    /// <summary>Loops preserve inclusive endpoints and finite/infinite repeats; markers and credits retain every authored value.</summary>
    /// <param name="sampleRate">A known rate or zero, which suppresses unsupported seconds conversion.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void SectionsRetainLoopsCuesCreditsAndRawText(int sampleRate)
    {
        var payload = MetadataFixture(sampleRate);
        var wave = WaveFile.Read(payload);
        var document = AudioDetailsPresentation.Create(Reference(payload), wave, new object(), 4);
        var strings = Strings();

        Assert.Equal(SectionHeadings, document.Sections.Select(section => section.Title.Resolve(strings)));
        Assert.Equal(2, document.Sections[0].Properties.Count);
        var loops = document.Sections[0].Properties;
        Assert.All(loops, property => Assert.Equal("Region", property.Name.Resolve(strings)));
        Assert.Equal(sampleRate > 0 ? "1–3 (0.50s–1.50s), repeats forever" : "1–3, repeats forever", loops[0].Value.Resolve(strings));
        Assert.Equal(sampleRate > 0 ? "4–6 (2.00s–3.00s), 3 time(s)" : "4–6, 3 time(s)", loops[1].Value.Resolve(strings));
        var markers = Values(document.Sections[1].Properties);
        Assert.Equal("frame 2", markers["Intro {raw}\nline"]);
        Assert.Equal("frame 1,234", markers["Cue 43"]);
        var credits = Values(document.Sections[2].Properties);
        Assert.Equal("2026", credits["Created"]);
        Assert.Equal("Engineer {1}", credits["Engineer"]);
        Assert.Equal("Tool", credits["Software"]);
        Assert.Equal("Subject", credits["Subject"]);
        Assert.Equal("Name", credits["Name"]);
        Assert.Equal("Performer", credits["Artist"]);
        Assert.Equal("Keep {0}\r\nline", credits["Comment"]);
        Assert.Equal("raw {9}\nnext", credits["XRAW"]);
        Assert.Equal(8, credits.Count);
    }

    /// <summary>Live resolution changes resources and numeric culture without changing source identifiers or rebuilding the document.</summary>
    [Fact]
    public void ExistingDocumentResolvesEnglishPseudoAndNumericCulture()
    {
        var payload = MetadataFixture(2);
        var originalBytes = (byte[])payload.Clone();
        var wave = WaveFile.Read(payload);
        var reference = Reference(payload, AudioOrigin.Recovered);
        var document = AudioDetailsPresentation.Create(reference, wave, new object(), 7);
        var english = Strings();
        var pseudo = Strings(pseudo: true);
        var french = AppStrings.Create(CultureInfo.GetCultureInfo("fr-FR"));

        Assert.Equal(reference.Name, document.Title.Resolve(pseudo));
        Assert.NotEqual(document.Facts[0].Value.Resolve(english), document.Facts[0].Value.Resolve(pseudo));
        Assert.Equal("4,00s", document.Facts.Single(property => property.Name.Resolve(english) == "Duration").Value.Resolve(french));
        foreach (var section in document.Sections) Assert.NotEqual(section.Title.Resolve(english), section.Title.Resolve(pseudo));
        Assert.Equal("Intro {raw}\nline", document.Sections[1].Properties[0].Name.Resolve(pseudo));
        Assert.NotEqual(document.Sections[1].Properties[1].Name.Resolve(english), document.Sections[1].Properties[1].Name.Resolve(pseudo));
        foreach (var credit in document.Sections[2].Properties)
            Assert.Equal(credit.Value.Resolve(english), credit.Value.Resolve(pseudo));
        Assert.Equal("XRAW", document.Sections[2].Properties[^1].Name.Resolve(pseudo));
        Assert.NotEqual(document.Note!.Resolve(english), document.Note.Resolve(pseudo));
        Assert.Equal("Intro {raw}\nline", wave.Cues[0].Label);
        Assert.Equal(originalBytes, payload);
        Assert.Same(reference, document.Domain.CatalogIdentity);
    }

    /// <summary>Recovered and non-PCM warnings compose without losing either meaning or formatting codec identifiers as resources.</summary>
    /// <param name="recovered">Whether source provenance requires the recovery note.</param>
    /// <param name="tag">The original PCM or compressed codec.</param>
    [Theory]
    [InlineData(false, WaveFormatTag.Pcm)]
    [InlineData(true, WaveFormatTag.Pcm)]
    [InlineData(false, WaveFormatTag.MpegLayer3)]
    [InlineData(true, WaveFormatTag.MpegLayer3)]
    public void ContextualNotesRetainBothConditions(bool recovered, WaveFormatTag tag)
    {
        var payload = WavePcmFixture.Create([1, 2, 3, 4], tag);
        var document = AudioDetailsPresentation.Create(Reference(payload, recovered ? AudioOrigin.Recovered : AudioOrigin.LooseFile),
            WaveFile.Read(payload), new object(), 0);
        if (!recovered && tag == WaveFormatTag.Pcm)
        {
            Assert.Null(document.Note);
            return;
        }
        var note = Assert.IsType<DocumentText>(document.Note).Resolve(Strings());
        Assert.Equal(recovered, note.Contains("not in the container's directory", StringComparison.Ordinal));
        Assert.Equal(tag != WaveFormatTag.Pcm, note.Contains("Encoded as MpegLayer3, so it cannot be loop-spliced.", StringComparison.Ordinal));
    }

    /// <summary>Known machine codec names remain invariant; only the unknown caption and surrounding display syntax localize.</summary>
    /// <param name="tag">A known or unknown format tag.</param>
    /// <param name="bits">Optional sample width.</param>
    /// <param name="expected">The exact existing format caption.</param>
    [Theory]
    [InlineData(WaveFormatTag.Pcm, 16, "32000 Hz 2ch 16-bit Pcm")]
    [InlineData(WaveFormatTag.MpegLayer3, 0, "32000 Hz 2ch MpegLayer3")]
    [InlineData(WaveFormatTag.Unknown, 0, "32000 Hz 2ch tag ?")]
    public void FormatCaptionRemainsDeferred(WaveFormatTag tag, int bits, string expected)
    {
        var text = AudioDetailsPresentation.Format(new WaveFormat(tag, 2, 32000, 0, 1, bits));
        Assert.Equal(expected, text.Resolve(Strings()));
        Assert.NotEqual(expected, text.Resolve(Strings(pseudo: true)));
        if (tag != WaveFormatTag.Unknown) Assert.Contains(tag.ToString(), text.Resolve(Strings(pseudo: true)), StringComparison.Ordinal);
    }

    /// <summary>Equal names and offsets cannot collide across occurrences, source identities or source replacement generations.</summary>
    [Fact]
    public void OccurrenceAndGenerationIdentityAreExact()
    {
        var payload = WavePcmFixture.Create([0, 1, 2, 3]);
        var wave = WaveFile.Read(payload);
        var reference = Reference(payload);
        var duplicate = reference with { };
        var source = new object();
        var first = AudioDetailsPresentation.Create(reference, wave, source, 5);
        var second = AudioDetailsPresentation.Create(duplicate, wave, source, 5);
        var replacement = AudioDetailsPresentation.Create(reference, wave, source, 6);
        var otherSource = AudioDetailsPresentation.Create(reference, wave, new object(), 5);

        Assert.Equal(reference, duplicate);
        Assert.NotSame(reference, duplicate);
        Assert.Same(reference, first.Domain.CatalogIdentity);
        Assert.Same(duplicate, second.Domain.CatalogIdentity);
        Assert.Same(source, first.Domain.SourceIdentity);
        Assert.Equal(5, first.Domain.SourceGeneration);
        Assert.Equal(6, replacement.Domain.SourceGeneration);
        Assert.NotEqual(first.Target, second.Target);
        Assert.NotEqual(first.Target, replacement.Target);
        Assert.NotEqual(first.Target, otherSource.Target);
        Assert.Same(first.Domain, first.Target!.Domain);
        Assert.Equal(0, first.Target.OccurrenceIndex);
    }

    /// <summary>Encoded candidates retain unknown timing and known zero without inventing WAVE metadata.</summary>
    /// <param name="probed">Whether admitted track metadata is available.</param>
    /// <param name="seconds">The admitted duration, or null when it is unknown.</param>
    /// <param name="expectedDuration">The English duration caption.</param>
    [Theory]
    [InlineData(false, null, "Unknown")]
    [InlineData(true, null, "Unknown")]
    [InlineData(true, 0d, "0.00s")]
    [InlineData(true, 2.5d, "2.50s")]
    public void EncodedFactsUseOnlyAdmittedMetadata(bool probed, double? seconds, string expectedDuration)
    {
        var reference = EncodedReference();
        TimeSpan? duration = seconds is { } value ? TimeSpan.FromSeconds(value) : null;
        var metadata = probed
            ? new MediaFileMetadata(duration, 2, 0)
            : null;
        var document = AudioDetailsPresentation.CreateEncoded(reference, metadata, new object(), 3);
        var facts = Values(document.Facts);
        string[] expectedNames = probed
            ? ["Source", "File", "Duration", "Stored bytes", "Audio tracks"]
            : ["Source", "File", "Duration", "Stored bytes"];

        Assert.Equal(expectedNames, document.Facts.Select(property => property.Name.Resolve(Strings())));
        Assert.Equal("loose file", facts["Source"]);
        Assert.Equal(reference.RelativePath, facts["File"]);
        Assert.Equal(expectedDuration, facts["Duration"]);
        Assert.Equal("8,192", facts["Stored bytes"]);
        if (probed) Assert.Equal("2", facts["Audio tracks"]);
        Assert.Equal(probed ? "2 audio track(s)" : "Audio metadata not yet available.",
            AudioDetailsPresentation.EncodedFormat(metadata).Resolve(Strings()));
        Assert.Empty(document.Sections);
        Assert.Null(document.Note);
    }

    /// <summary>Encoded titles preserve the original extension while occurrence, source and generation remain exact identities.</summary>
    [Fact]
    public void EncodedOccurrenceRetainsFilenameAndInspectionIdentity()
    {
        var reference = EncodedReference();
        var duplicate = reference with { };
        var source = new object();
        var first = AudioDetailsPresentation.CreateEncoded(reference, null, source, 5);
        var second = AudioDetailsPresentation.CreateEncoded(duplicate, null, source, 5);
        var replacement = AudioDetailsPresentation.CreateEncoded(reference, null, source, 6);
        var otherSource = AudioDetailsPresentation.CreateEncoded(reference, null, new object(), 5);

        Assert.Equal("voice {1}.Mp3", first.Title.Resolve(Strings()));
        Assert.Equal(reference, duplicate);
        Assert.NotSame(reference, duplicate);
        Assert.Same(reference, first.Domain.CatalogIdentity);
        Assert.Same(duplicate, second.Domain.CatalogIdentity);
        Assert.Same(source, first.Domain.SourceIdentity);
        Assert.Equal(5, first.Domain.SourceGeneration);
        Assert.Equal(6, replacement.Domain.SourceGeneration);
        Assert.NotEqual(first.Target, second.Target);
        Assert.NotEqual(first.Target, replacement.Target);
        Assert.NotEqual(first.Target, otherSource.Target);
        Assert.Same(first.Domain, first.Target!.Domain);
        Assert.Equal(0, first.Target.OccurrenceIndex);
    }

    /// <summary>The same encoded document and player captions resolve new resources and cultures without changing authored paths.</summary>
    [Fact]
    public void EncodedDetailsAndCaptionsRemainLiveLocalized()
    {
        var reference = EncodedReference();
        var metadata = new MediaFileMetadata(TimeSpan.FromSeconds(2.5), 1000, 0);
        var document = AudioDetailsPresentation.CreateEncoded(reference, metadata, new object(), 0);
        var pending = AudioDetailsPresentation.EncodedFormat(null);
        var format = AudioDetailsPresentation.EncodedFormat(metadata);
        var english = Strings();
        var pseudo = Strings(pseudo: true);
        var frenchCulture = CultureInfo.GetCultureInfo("fr-FR");
        var french = AppStrings.Create(frenchCulture);
        var duration = document.Facts.Single(property => property.Name.Resolve(english) == "Duration");
        var file = document.Facts.Single(property => property.Name.Resolve(english) == "File");
        var tracks = document.Facts.Single(property => property.Name.Resolve(english) == "Audio tracks");

        Assert.Equal("2,50s", duration.Value.Resolve(french));
        Assert.Equal("1,000 audio track(s)", format.Resolve(english));
        Assert.Contains(1000.ToString("N0", frenchCulture), format.Resolve(french), StringComparison.Ordinal);
        Assert.NotEqual(format.Resolve(english), format.Resolve(pseudo));
        Assert.NotEqual(pending.Resolve(english), pending.Resolve(pseudo));
        Assert.NotEqual(tracks.Name.Resolve(english), tracks.Name.Resolve(pseudo));
        Assert.NotEqual(document.Facts[0].Value.Resolve(english), document.Facts[0].Value.Resolve(pseudo));
        Assert.Equal(reference.RelativePath, file.Value.Resolve(pseudo));
        Assert.Equal("voice {1}.Mp3", document.Title.Resolve(pseudo));
    }

    /// <summary>A filename hint cannot route WAVE or container occurrences through encoded details.</summary>
    /// <param name="origin">The occurrence's source kind.</param>
    /// <param name="kind">Its explicit payload admission kind.</param>
    [Theory]
    [InlineData(AudioOrigin.LooseFile, AudioPayloadKind.Wave)]
    [InlineData(AudioOrigin.LiveChunk, AudioPayloadKind.EncodedCandidate)]
    [InlineData(AudioOrigin.Recovered, AudioPayloadKind.EncodedCandidate)]
    public void EncodedDetailsRejectOtherOccurrenceKinds(AudioOrigin origin, AudioPayloadKind kind)
    {
        var reference = EncodedReference() with { Origin = origin, PayloadKind = kind };

        Assert.Throws<ArgumentException>(() => AudioDetailsPresentation.CreateEncoded(reference,
            new MediaFileMetadata(TimeSpan.Zero, 1, 0), new object(), 0));
    }

    /// <summary>Creates an explicit encoded candidate with raw punctuation and an original mixed-case filename.</summary>
    private static AudioRef EncodedReference() => Reference([], AudioOrigin.LooseFile) with
    {
        PayloadKind = AudioPayloadKind.EncodedCandidate,
        SourcePath = Path.Combine("absent", "scene", "voice {1}.Mp3"),
        RelativePath = "scene/voice {1}.Mp3",
        Length = 8192,
        ChunkId = -1
    };

    /// <summary>Creates a catalog occurrence whose paths need not exist because presentation performs no I/O.</summary>
    private static AudioRef Reference(byte[] payload, AudioOrigin origin = AudioOrigin.LiveChunk) => new()
    {
        Origin = origin,
        SourcePath = Path.Combine("absent", "same {voice}.omt"),
        Name = "same {voice}",
        RelativePath = "scene/voice {1}.sbv",
        ChunkId = 417,
        Offset = 1024,
        Length = payload.Length
    };

    /// <summary>Uses independent little-endian RIFF chunks to encode two loops, labeled/unlabeled markers and all retained credit tags.</summary>
    private static byte[] MetadataFixture(int sampleRate)
    {
        var payload = WavePcmFixture.Create(new byte[8], sampleRate: sampleRate, loopStart: 1, loopEnd: 3);
        var loop = new byte[60];
        BinaryPrimitives.WriteInt32LittleEndian(loop.AsSpan(28), 1);
        BinaryPrimitives.WriteInt32LittleEndian(loop.AsSpan(44), 4);
        BinaryPrimitives.WriteInt32LittleEndian(loop.AsSpan(48), 6);
        BinaryPrimitives.WriteInt32LittleEndian(loop.AsSpan(56), 3);
        payload = WaveDisplayDurationFixture.WithChunk(payload, "smpl"u8, loop);
        var cues = new byte[52];
        BinaryPrimitives.WriteInt32LittleEndian(cues, 2);
        BinaryPrimitives.WriteInt32LittleEndian(cues.AsSpan(4), 42);
        BinaryPrimitives.WriteInt32LittleEndian(cues.AsSpan(24), 2);
        BinaryPrimitives.WriteInt32LittleEndian(cues.AsSpan(28), 43);
        BinaryPrimitives.WriteInt32LittleEndian(cues.AsSpan(48), 1234);
        payload = WaveDisplayDurationFixture.WithChunk(payload, "cue "u8, cues);
        var label = new byte[4 + Encoding.Latin1.GetByteCount("Intro {raw}\nline\0")];
        BinaryPrimitives.WriteInt32LittleEndian(label, 42);
        Encoding.Latin1.GetBytes("Intro {raw}\nline\0", label.AsSpan(4));
        payload = WaveDisplayDurationFixture.WithChunk(payload, "LIST"u8, ListBody("adtl", ("labl", label)));
        (string Tag, string Value)[] credits =
        [
            ("ICRD", "2026"), ("IENG", "Engineer {1}"), ("ISFT", "Tool"), ("ISBJ", "Subject"),
            ("INAM", "Name"), ("IART", "Performer"), ("ICMT", "Keep {0}\r\nline"), ("XRAW", "raw {9}\nnext")
        ];
        return WaveDisplayDurationFixture.WithChunk(payload, "LIST"u8,
            ListBody("INFO", credits.Select(static item => (item.Tag, Encoding.Latin1.GetBytes(item.Value + "\0"))).ToArray()));
    }

    /// <summary>Writes independently padded LIST subchunks without using the application parser or presentation adapter.</summary>
    private static byte[] ListBody(string kind, params (string Tag, byte[] Bytes)[] entries)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes(kind));
        foreach (var entry in entries)
        {
            writer.Write(Encoding.ASCII.GetBytes(entry.Tag));
            writer.Write(entry.Bytes.Length);
            writer.Write(entry.Bytes);
            if ((entry.Bytes.Length & 1) != 0) writer.Write((byte)0);
        }
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Resolves rows through the actual embedded English catalog so missing keys cannot masquerade as passing output.</summary>
    private static Dictionary<string, string> Values(IEnumerable<DocumentProperty> rows)
    {
        var strings = Strings();
        return rows.ToDictionary(property => property.Name.Resolve(strings), property => property.Value.Resolve(strings));
    }

    /// <summary>Supplies real English resources or their pseudo-localized expansion.</summary>
    private static IStringCatalog Strings(bool pseudo = false) => AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
