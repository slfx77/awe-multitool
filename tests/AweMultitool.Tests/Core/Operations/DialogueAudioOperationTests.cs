using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Helpers;
using Slfx77.Multitool.Media.Audio;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks registered dialogue preparation ownership, verified publication and bounded voice discovery.</summary>
public sealed class DialogueAudioOperationTests
{
    /// <summary>Prepared voices are independent snapshots whose retirement cannot delete another active preview.</summary>
    /// <returns>Completion after both prepared files have been compared and retired.</returns>
    [Fact]
    public async Task PreviewSnapshotsRetainVerifiedBytesUntilTheirOwnDisposal()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = WaveTestData.Create(0x31);
        var candidate = WriteCandidate(directory.Root, bytes);
        string firstPath;
        string secondPath;

        await using (var first = await AweOperations.PrepareDialogueAudioAsync(new(candidate), token))
        {
            firstPath = first.FilePath;
            await using (var second = await AweOperations.PrepareDialogueAudioAsync(new(candidate), token))
            {
                secondPath = second.FilePath;
                Assert.NotEqual(firstPath, secondPath);
                Assert.NotEqual(Path.GetFullPath(candidate.Audio.SourcePath), Path.GetFullPath(firstPath));
                await File.WriteAllBytesAsync(candidate.Audio.SourcePath, WaveTestData.Create(0x61), token);

                Assert.Equal(bytes, await File.ReadAllBytesAsync(firstPath, token));
                Assert.Equal(bytes, await File.ReadAllBytesAsync(secondPath, token));
            }
            Assert.False(File.Exists(secondPath));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(firstPath, token));
        }

        Assert.False(File.Exists(firstPath));
        Assert.True(File.Exists(candidate.Audio.SourcePath));
    }

    /// <summary>Exported original bytes remain at the requested destination after the result releases its ownership.</summary>
    /// <returns>Completion after export disposal and byte-for-byte validation.</returns>
    [Fact]
    public async Task ExportedVoiceSurvivesResultDisposal()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = WaveTestData.Create(0x41);
        var candidate = WriteCandidate(directory.Root, bytes);
        var destination = Path.Combine(directory.Root, "output", "VO", "scene", "sceneaaa.wav");

        await using (var result = await AweOperations.PrepareDialogueAudioAsync(new(candidate, destination), token))
        {
            Assert.Equal(Path.GetFullPath(destination), Path.GetFullPath(result.FilePath));
        }

        Assert.Equal(bytes, await File.ReadAllBytesAsync(destination, token));
        Assert.Single(Directory.GetFiles(Path.Combine(directory.Root, "output"), "*", SearchOption.AllDirectories));
    }

    /// <summary>Length and hash changes both fail before a preview or export result can be published.</summary>
    /// <param name="export">Whether preparation requests a permanent export destination.</param>
    /// <param name="append">Whether to append a byte instead of changing an existing sample.</param>
    /// <returns>Completion after the expected source-change failure and destination inspection.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ChangedVoiceFailsBeforePublication(bool export, bool append)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = WaveTestData.Create(0x29);
        var candidate = WriteCandidate(directory.Root, bytes);
        byte[] changed = append ? [.. bytes, 0] : WaveTestData.Create(0x59);
        await File.WriteAllBytesAsync(candidate.Audio.SourcePath, changed, token);
        var output = Path.Combine(directory.Root, "output");
        var destination = Path.Combine(output, "voice.wav");

        await Assert.ThrowsAnyAsync<IOException>(() => AweOperations.PrepareDialogueAudioAsync(
            new(candidate, export ? destination : null), token));

        Assert.False(File.Exists(destination));
        if (Directory.Exists(output)) Assert.Empty(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>An existing export is never overwritten, and staging does not leave another output file behind.</summary>
    /// <returns>Completion after overwrite refusal and original-output verification.</returns>
    [Fact]
    public async Task ExistingExportIsUnchangedAfterRefusal()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var candidate = WriteCandidate(directory.Root, WaveTestData.Create(0x21));
        var output = Path.Combine(directory.Root, "output");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, "voice.wav");
        var original = WaveTestData.Create(0x72);
        await File.WriteAllBytesAsync(destination, original, token);

        await Assert.ThrowsAnyAsync<IOException>(() => AweOperations.PrepareDialogueAudioAsync(
            new(candidate, destination), token));

        Assert.Equal(original, await File.ReadAllBytesAsync(destination, token));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>A canceled registered request creates no output directory or file.</summary>
    /// <returns>Completion after cancellation is observed before publication.</returns>
    [Fact]
    public async Task PreCanceledRequestCreatesNoOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var candidate = WriteCandidate(directory.Root, WaveTestData.Create(0x33));
        var output = Path.Combine(directory.Root, "not-created");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareDialogueAudioAsync(
            new(candidate, Path.Combine(output, "voice.wav")), canceled.Token));

        Assert.False(Directory.Exists(output));
    }

    /// <summary>Dialogue preparation rejects container ranges and invalid loose-file references before writing output.</summary>
    /// <param name="origin">The proposed source ownership kind.</param>
    /// <param name="offset">The proposed start within the original voice.</param>
    /// <param name="negativeLength">Whether the proposed length is invalid.</param>
    /// <returns>Completion after admission fails without creating output.</returns>
    [Theory]
    [InlineData(AudioOrigin.LiveChunk, 0, false)]
    [InlineData(AudioOrigin.LooseFile, 1, false)]
    [InlineData(AudioOrigin.LooseFile, 0, true)]
    public async Task InvalidCandidateCannotPublish(AudioOrigin origin, int offset, bool negativeLength)
    {
        using var directory = new ModelExportTestDirectory();
        var candidate = WriteCandidate(directory.Root, WaveTestData.Create(0x45));
        candidate = candidate with
        {
            Audio = candidate.Audio with
            {
                Origin = origin,
                Offset = offset,
                Length = negativeLength ? -1 : candidate.Audio.Length
            }
        };
        var output = Path.Combine(directory.Root, "not-created");

        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareDialogueAudioAsync(
            new(candidate, Path.Combine(output, "voice.wav")), TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(output));
    }

    /// <summary>Waveform cursors read the verified preview snapshot independently after the original voice changes.</summary>
    /// <returns>Completion after both cursors reach their own expected frame positions and release the prepared file.</returns>
    [Fact]
    public async Task IndependentWaveformCursorsReadPreparedSnapshot()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var candidate = WriteCandidate(directory.Root, WaveTestData.Create(0x40));
        await using var prepared = await AweOperations.PrepareDialogueAudioAsync(new(candidate), token);
        await File.WriteAllBytesAsync(candidate.Audio.SourcePath, WaveTestData.Create(0xC0), token);
        await using var firstInput = File.OpenRead(prepared.FilePath);
        await using var secondInput = File.OpenRead(prepared.FilePath);
        await using var first = await PcmWaveReader.OpenAsync(firstInput,
            leaveOpen: true, cancellationToken: token);
        await using var second = await PcmWaveReader.OpenAsync(secondInput,
            leaveOpen: true, cancellationToken: token);
        var sample = new float[1];
        var samples = new float[4];

        Assert.Equal(1, await first.ReadAsync(sample, token));
        Assert.Equal(-0.5f, sample[0]);
        Assert.Equal(4, await second.ReadAsync(samples, token));
        Assert.All(samples, value => Assert.Equal(-0.5f, value));
        Assert.Equal(3, await first.ReadAsync(samples, token));
        Assert.Equal(0, await second.ReadAsync(samples, token));
        Assert.Equal(4, first.FrameCount);
        Assert.Equal(4, second.FrameCount);
    }

    /// <summary>Discovery fingerprints a multi-megabyte voice without allocating its complete payload.</summary>
    [Fact]
    public void DialogueDiscoveryAllocationRemainsBelowVoicePayloadSize()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var table = WriteTable(directory.Root);
        var tiny = WriteCandidate(directory.Root, WaveTestData.Create(0x39));
        _ = DialogueAudioResolver.Load(table, token);
        const int dataLength = 4 * 1024 * 1024;
        var large = new byte[44 + dataLength];
        WaveTestData.Create(0x39).CopyTo(large, 0);
        BinaryPrimitives.WriteInt32LittleEndian(large.AsSpan(4), large.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(large.AsSpan(40), dataLength);
        large.AsSpan(44).Fill(0x39);
        File.WriteAllBytes(tiny.Audio.SourcePath, large);
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(large));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var report = DialogueAudioResolver.Load(table, token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var row = Assert.Single(report.Rows);
        Assert.Equal(DialogueAudioStatus.Matched, row.Status);
        var voice = Assert.Single(row.Candidates);
        Assert.Equal(large.Length, voice.Audio.Length);
        Assert.Equal(expectedHash, voice.Sha256);
        Assert.True(allocated < dataLength, $"Discovery allocated {allocated} bytes for a {dataLength}-byte voice.");
    }

    /// <summary>Writes one valid original loose voice and derives the exact candidate identity from those bytes.</summary>
    /// <param name="root">The validated test-owned installation directory.</param>
    /// <param name="bytes">Complete original RIFF WAVE bytes.</param>
    /// <returns>A source reference and hash matching the created file.</returns>
    private static DialogueAudioCandidate WriteCandidate(string root, byte[] bytes)
    {
        var path = Path.Combine(root, "VO", "scene", "sceneaaa.sbv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return new DialogueAudioCandidate(AudioCatalog.DescribeLoose(root, path, bytes),
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    /// <summary>Writes a minimal authored scene table with one verified-layout voice reference.</summary>
    /// <param name="root">The validated test-owned installation directory.</param>
    /// <returns>The table path passed to the real discovery implementation.</returns>
    private static string WriteTable(string root)
    {
        var path = Path.Combine(root, "Dialogue", "scene.sbt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var output = File.Create(path);
        using var writer = new BinaryWriter(output, Encoding.ASCII);
        writer.Write((ushort)2);
        foreach (var line in new[] { "Scene\tConver.\tThread\tNest\tSpeaker\tLine", "scene\ta\ta\ta\tspeaker\tWords" })
        {
            var bytes = Encoding.ASCII.GetBytes(line + "\n");
            writer.Write((ushort)bytes.Length);
            foreach (var value in bytes) writer.Write((byte)(value ^ 0x30));
        }
        return path;
    }
}
