using AweMultitool.Core.Formats.Audio;
using AweMultitool.Tests.Core.Formats.Archives;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Checks opt-in discovery of recovery candidates without changing indexed audio or running the carver during discovery.</summary>
public sealed class AudioCatalogRecoveryTests
{
    /// <summary>A bank with only an unreferenced sound becomes reachable only through explicit candidate admission.</summary>
    [Fact]
    public void RecoveryOnlyBankRequiresOptInAndRetainsExactRecoverablePayload()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var bytes = StreamingOmtCarverFixture.Container([(128, wave, false)]);
        var path = Write(directory.Root, "orphan.omt", bytes);

        Assert.Empty(AudioCatalog.Scan(directory.Root, token));
        Assert.Empty(AudioCatalog.Scan(directory.Root, includeRecoveryCandidates: false, token));
        var candidate = Assert.Single(AudioCatalog.Scan(directory.Root, includeRecoveryCandidates: true, token));

        Assert.Equal(path, candidate.Path);
        Assert.Equal("orphan.omt", candidate.DisplayName);
        Assert.False(candidate.IsLooseFiles);
        Assert.Empty(candidate.Live);
        Assert.Equal(TimeSpan.Zero, candidate.Duration);
        using var input = File.OpenRead(candidate.Path);
        var recovered = Assert.Single(AudioCatalog.Recover(candidate.Path, input, token));
        Assert.Equal(AudioOrigin.Recovered, recovered.Origin);
        Assert.Equal(path, recovered.SourcePath);
        Assert.Equal(128, recovered.Offset);
        Assert.Equal(wave.Length, recovered.Length);
        Assert.False(recovered.IsDuplicateOfLiveChunk);
        Assert.False(recovered.IsSilent);
        Assert.NotNull(recovered.Info);
        Assert.Equal(wave, AudioCatalog.ReadPayload(recovered));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.Root)));
    }

    /// <summary>Opt-in inserts candidates in existing bank order without changing live references, timing or the last loose group.</summary>
    [Fact]
    public void CandidateAdmissionPreservesIndexedBankAndLooseMetadataAndOrdering()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        Write(directory.Root, "z-live.omt", StreamingOmtCarverFixture.Container([(8, wave, true)]));
        Write(directory.Root, "a-candidate.omt", StreamingOmtCarverFixture.Container([(128, wave, false)]));
        Write(directory.Root, Path.Combine("voices", "line.SBV"), wave);

        var indexed = AudioCatalog.Scan(directory.Root, token);
        var admitted = AudioCatalog.Scan(directory.Root, includeRecoveryCandidates: true, token);

        Assert.Equal(["z-live.omt", "Loose files"], indexed.Select(source => source.DisplayName));
        Assert.Equal(["a-candidate.omt", "z-live.omt", "Loose files"], admitted.Select(source => source.DisplayName));
        Assert.Empty(admitted[0].Live);
        for (var index = 0; index < indexed.Count; index++)
        {
            var before = indexed[index];
            var after = admitted[index + 1];
            Assert.Equal(before.Path, after.Path);
            Assert.Equal(before.IsLooseFiles, after.IsLooseFiles);
            Assert.Equal(before.Duration, after.Duration);
            Assert.Equal(before.Live.ToArray(), after.Live.ToArray());
            Assert.Equal(wave, AudioCatalog.ReadPayload(Assert.Single(after.Live)));
        }
        Assert.True(admitted[^1].IsLooseFiles);
    }

    /// <summary>Candidate admission validates only the directory; unrelated unsupported free-space content is not decoded.</summary>
    [Fact]
    public void CandidateDiscoveryDoesNotCarveAndStillRejectsInvalidContainers()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var path = Write(directory.Root, "candidate.omt", StreamingOmtCarverFixture.Container(
            [(128, StreamingOmtCarverFixture.Shape([], version: 3), false)]));
        Write(directory.Root, "invalid.omt", "0MF2"u8.ToArray());
        Write(directory.Root, "unrecognized.omt", "not an OMT"u8.ToArray());

        var candidate = Assert.Single(AudioCatalog.Scan(directory.Root, includeRecoveryCandidates: true, token));

        Assert.Equal(path, candidate.Path);
        Assert.Empty(candidate.Live);
        using var input = File.OpenRead(path);
        Assert.Throws<NotSupportedException>(() => AudioCatalog.Recover(path, input, token));
    }

    /// <summary>Candidate admission never turns a canceled catalog request into a successful empty result.</summary>
    /// <param name="includeRecoveryCandidates">Whether unindexed containers are eligible for discovery.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CandidatePolicyPreservesPreCancellation(bool includeRecoveryCandidates)
    {
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, "candidate.omt", StreamingOmtCarverFixture.Container(
            [(128, StreamingOmtCarverFixture.Wave([1, 2, 3, 4]), false)]));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            AudioCatalog.Scan(directory.Root, includeRecoveryCandidates, cancellation.Token));
    }

    /// <summary>Writes independently encoded fixture bytes inside the existing owned test directory.</summary>
    /// <param name="root">The fixture's isolated temporary root.</param>
    /// <param name="relativePath">The source-relative filename, including any nested directory.</param>
    /// <param name="bytes">The exact source payload.</param>
    /// <returns>The complete original source path.</returns>
    private static string Write(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
