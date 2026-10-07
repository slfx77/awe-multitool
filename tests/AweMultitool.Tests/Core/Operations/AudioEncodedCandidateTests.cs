using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks explicit loose-media hints, immutable preparation and original-byte exports without loading codecs.</summary>
public sealed class AudioEncodedCandidateTests
{
    /// <summary>Every existing encoded Files hint is opt-in, preserves unknown metadata and leaves old catalog JSON unchanged.</summary>
    /// <param name="extension">An existing Files audio suffix, including mixed case.</param>
    [Theory]
    [InlineData(".MP3")]
    [InlineData(".FlAc")]
    [InlineData(".ogg")]
    [InlineData(".AiF")]
    [InlineData(".aiff")]
    [InlineData(".wma")]
    [InlineData(".AAC")]
    [InlineData(".m4a")]
    public async Task EncodedHintsRequireOptInAndDoNotProbeOrChangeLegacySerialization(string extension)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await WriteAsync(directory.Root, "existing.wav", WavePcmFixture.Create([0, 128, 255]));
        // Deliberately not playable: discovery and immutable copying must not run or require a codec.
        var payload = "unprobed encoded candidate"u8.ToArray();
        var candidatePath = await WriteAsync(directory.Root, Path.Combine("nested", "candidate" + extension), payload);
        await WriteAsync(directory.Root, "ignored.txt", payload);
        await WriteAsync(directory.Root, "malformed.wav", payload);
        await WriteAsync(directory.Root, "malformed.sbv", payload);

        var legacy = AudioCatalog.Scan(directory.Root, token);
        Assert.Equal(JsonSerializer.Serialize(legacy, AudioCandidateJsonContext.Default.IReadOnlyListAudioSource), JsonSerializer.Serialize(
            AudioCatalog.Scan(directory.Root, includeRecoveryCandidates: false, token), AudioCandidateJsonContext.Default.IReadOnlyListAudioSource));
        Assert.Equal(JsonSerializer.Serialize(legacy, AudioCandidateJsonContext.Default.IReadOnlyListAudioSource), JsonSerializer.Serialize(
            AudioCatalog.Scan(directory.Root, includeRecoveryCandidates: true, token), AudioCandidateJsonContext.Default.IReadOnlyListAudioSource));
        var legacyItem = Assert.Single(Assert.Single(legacy).Live);
        Assert.Equal(AudioPayloadKind.Wave, legacyItem.PayloadKind);
        Assert.NotNull(legacyItem.Info);

        var admitted = Assert.Single(AudioCatalog.Scan(directory.Root, false, true, token)).Live;
        Assert.Equal(2, admitted.Count);
        Assert.Equal(legacyItem, admitted[0]);
        var candidate = admitted[1];
        Assert.Equal(candidatePath, candidate.SourcePath);
        Assert.Equal(Path.Combine("nested", "candidate" + extension), candidate.RelativePath);
        Assert.Equal(AudioPayloadKind.EncodedCandidate, candidate.PayloadKind);
        Assert.Equal(AudioOrigin.LooseFile, candidate.Origin);
        Assert.Null(candidate.Info);
        Assert.Equal(payload.Length, candidate.Length);
        Assert.Equal("Audio", ArchiveAssetTypeHints.GetKindId(candidatePath));
        Assert.Equal(JsonSerializer.Serialize(candidate with { PayloadKind = AudioPayloadKind.Wave }, AudioCandidateJsonContext.Default.AudioRef),
            JsonSerializer.Serialize(candidate, AudioCandidateJsonContext.Default.AudioRef));
    }

    /// <summary>Candidate preparation retains exact bytes and original suffix while independent playback leases survive selection retirement.</summary>
    [Fact]
    public async Task CandidatePreparationPreservesOriginalBytesSuffixAndLease()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var payload = "not yet decoded; exact source bytes"u8.ToArray();
        var path = await WriteAsync(directory.Root, "voice.MP3", payload);
        var reference = Assert.Single(Assert.Single(AudioCatalog.Scan(directory.Root, false, true, token)).Live);
        await using var selected = await AweOperations.PrepareAudioPreviewAsync(reference, token);
        var preparedPath = selected.File.FilePath;
        Assert.Null(selected.Wave);
        Assert.Equal(".MP3", Path.GetExtension(preparedPath));
        Assert.Equal(payload, await File.ReadAllBytesAsync(preparedPath, token));
        await using var lease = selected.File.AcquireLease();
        await File.WriteAllBytesAsync(path, [1, 2, 3], token);
        await selected.DisposeAsync();
        Assert.Equal(payload, await File.ReadAllBytesAsync(preparedPath, token));
        Assert.Throws<ObjectDisposedException>(() => selected.File.AcquireLease());
        await lease.DisposeAsync();
        Assert.False(File.Exists(preparedPath));
    }

    /// <summary>RIFF magic remains authoritative under additional suffixes, and malformed RIFF never becomes an unprobed candidate.</summary>
    [Fact]
    public async Task WaveAuthoritySurvivesCandidateDiscovery()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var payload = WavePcmFixture.Create([0, 128, 255]);
        await WriteAsync(directory.Root, "real.WAVE", payload);
        await WriteAsync(directory.Root, "riff.mp3", payload);
        await WriteAsync(directory.Root, "broken.wav", "RIFF\0\0\0\0WAVE"u8.ToArray());
        var items = Assert.Single(AudioCatalog.Scan(directory.Root, false, true, token)).Live;
        Assert.Equal(3, items.Count);
        Assert.All(items, item => Assert.Equal(AudioPayloadKind.Wave, item.PayloadKind));
        foreach (var reference in items.Where(item => item.Info is not null))
        {
            await using var selected = await AweOperations.PrepareAudioPreviewAsync(reference, token);
            Assert.NotNull(selected.Wave);
            Assert.Equal(".wav", Path.GetExtension(selected.File.FilePath));
            Assert.Equal(payload, await File.ReadAllBytesAsync(selected.File.FilePath, token));
        }
        var broken = Assert.Single(items, item => item.Info is null);
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareAudioPreviewAsync(broken, token));
    }

    /// <summary>Existing collision reservations keep every sound, with WAVE names unchanged and candidate suffixes preserved verbatim.</summary>
    [Fact]
    public async Task SameStemExportsRemainDistinctAndByteExact()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var wave = WavePcmFixture.Create([0, 128, 255]);
        var encoded = "candidate payload remains encoded"u8.ToArray();
        await WriteAsync(directory.Root, "voice.wav", wave);
        await WriteAsync(directory.Root, "voice.MP3", encoded);
        var references = Assert.Single(AudioCatalog.Scan(directory.Root, false, true, token)).Live;
        using var reader = new AudioExportReadSession();
        var destination = Path.Combine(directory.Root, "output");
        var plan = new AudioExportPlan(reader, destination);
        var waveRequest = plan.Plan(Assert.Single(references, item => item.PayloadKind == AudioPayloadKind.Wave));
        var encodedRequest = plan.Plan(Assert.Single(references, item => item.PayloadKind == AudioPayloadKind.EncodedCandidate));

        Assert.Equal("voice", waveRequest.OutputName);
        Assert.Equal("voice-mp3", encodedRequest.OutputName);
        Assert.True(AudioExportOperation.Execute(waveRequest, token));
        Assert.True(await new AudioExportOperation().ExecuteAsync(encodedRequest, token));
        Assert.Equal(wave, await File.ReadAllBytesAsync(Path.Combine(destination, "loose", "voice.wav"), token));
        Assert.Equal(encoded, await File.ReadAllBytesAsync(Path.Combine(destination, "loose", "voice-mp3.MP3"), token));
        Assert.Equal(2, Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Canceled or truncated candidates cannot replace existing output or bypass the original bounded-range admission.</summary>
    [Fact]
    public async Task CandidateCancellationAndTruncationPreserveExistingOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await WriteAsync(directory.Root, "voice.flac", "exact candidate bytes"u8.ToArray());
        var reference = Assert.Single(Assert.Single(AudioCatalog.Scan(directory.Root, false, true, token)).Live);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => AudioCatalog.Scan(directory.Root, false, true, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareAudioPreviewAsync(reference, cancellation.Token));
        var truncated = reference with { Length = reference.Length + 1 };
        await Assert.ThrowsAsync<EndOfStreamException>(() => AweOperations.PrepareAudioPreviewAsync(truncated, token));

        var destination = Path.Combine(directory.Root, "output");
        var previous = "previous published bytes"u8.ToArray();
        var output = await WriteAsync(destination, "voice.flac", previous);
        using var reader = new AudioExportReadSession();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AudioExportOperation().ExecuteAsync(
            new AudioExportRequest(reader, reference, destination, "voice"), cancellation.Token));
        await Assert.ThrowsAsync<EndOfStreamException>(() => new AudioExportOperation().ExecuteAsync(
            new AudioExportRequest(reader, truncated, destination, "voice"), token));
        Assert.Equal(previous, await File.ReadAllBytesAsync(output, token));
        Assert.Equal(output, Assert.Single(Directory.GetFiles(destination)));
    }

    /// <summary>Only explicit loose encoded hints can bypass the WAVE reader; other provenance and forged kinds are rejected.</summary>
    [Fact]
    public async Task InvalidCandidateProvenanceAndKindAreRejected()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        await WriteAsync(directory.Root, "voice.ogg", "unprobed source"u8.ToArray());
        var candidate = Assert.Single(Assert.Single(AudioCatalog.Scan(directory.Root, false, true, token)).Live);
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareAudioPreviewAsync(
            candidate with { Origin = AudioOrigin.LiveChunk }, token));
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareAudioPreviewAsync(
            candidate with { PayloadKind = (AudioPayloadKind)99 }, token));
        Assert.Throws<ArgumentException>(() => AudioExportLayout.FileExtension(candidate with { SourcePath = "voice.wav" }));
        Assert.Throws<ArgumentException>(() => AudioExportLayout.FileExtension(candidate with { SourcePath = "voice.txt" }));
    }

    /// <summary>Writes small independently authored bytes without a media encoder or source corpus.</summary>
    /// <param name="root">The owned test directory.</param>
    /// <param name="relativePath">The source-relative name, retaining its exact suffix.</param>
    /// <param name="payload">Original bytes, including deliberately unprobed candidates.</param>
    /// <returns>The complete created path.</returns>
    private static async Task<string> WriteAsync(string root, string relativePath, byte[] payload)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, payload, TestContext.Current.CancellationToken);
        return path;
    }
}
