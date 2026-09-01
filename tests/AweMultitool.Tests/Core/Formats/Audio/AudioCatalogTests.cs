using AweMultitool.Core.Formats.Audio;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>Discovery and identity gates for sounds shipped outside OMT containers.</summary>
public sealed class AudioCatalogTests(TestPaths paths)
{
    [Fact]
    public void ScanMagicSniffsLooseWaveFilesAndKeepsTheirRelativeIdentity()
    {
        var root = TempDirectory();
        try
        {
            var firstBytes = WaveTestData.Create(0x11);
            var secondBytes = WaveTestData.Create(0x22);
            var first = Write(root, Path.Combine("voices", "scene-a", "line.SBV"), firstBytes);
            var second = Write(root, Path.Combine("voices", "scene-b", "line.WaV"), secondBytes);
            Write(root, Path.Combine("voices", "not-a-wave.wav"), "not RIFF"u8.ToArray());
            Write(root, Path.Combine("voices", "hidden.bin"), WaveTestData.Create(0x33));

            var source = Assert.Single(AudioCatalog.Scan(
                root, TestContext.Current.CancellationToken));

            Assert.True(source.IsLooseFiles);
            Assert.Equal("Loose files", source.DisplayName);
            Assert.Equal(2, source.Live.Count);

            var firstItem = Assert.Single(source.Live, item =>
                string.Equals(item.SourcePath, first, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(AudioOrigin.LooseFile, firstItem.Origin);
            Assert.Equal(Path.Combine("voices", "scene-a", "line.SBV"), firstItem.RelativePath);
            Assert.Equal("line", firstItem.Name);
            Assert.NotNull(firstItem.Info);
            Assert.Equal(firstBytes, AudioCatalog.ReadPayload(firstItem));

            var secondItem = Assert.Single(source.Live, item =>
                string.Equals(item.SourcePath, second, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(Path.Combine("voices", "scene-b", "line.WaV"), secondItem.RelativePath);
            Assert.Equal(secondBytes, AudioCatalog.ReadPayload(secondItem));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ScanHonoursAnAlreadyCancelledRequest()
    {
        var root = TempDirectory();
        try
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            Assert.Throws<OperationCanceledException>(() =>
                AudioCatalog.Scan(root, cancellation.Token));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ReadPayloadRejectsAChunkThatExtendsPastTheSourceFile()
    {
        var root = TempDirectory();
        try
        {
            var path = Write(root, "truncated.omt", [0x10, 0x20, 0x30, 0x40]);
            var item = new AudioRef
            {
                Origin = AudioOrigin.LiveChunk,
                SourcePath = path,
                Name = "truncated",
                Offset = 2,
                Length = 4,
            };

            Assert.Throws<EndOfStreamException>(() => AudioCatalog.ReadPayload(item));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [CorpusFact]
    public void JimmyContainerCatalogueRemainsCompleteAndHasNoLoosePseudoSource()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var sources = AudioCatalog.Scan(
            paths.InstalledDir!, TestContext.Current.CancellationToken);

        Assert.Equal(42, sources.Count);
        Assert.DoesNotContain(sources, source => source.IsLooseFiles);
        Assert.Equal(875, sources.Sum(source => source.Live.Count));
    }

    [CorpusFact]
    public void LaterGamesExposeEveryLooseRiffWithARootRelativePath()
    {
        Assert.SkipUnless(
            paths.HasAll(AweGame.Movie, AweGame.LightsCameraPants, AweGame.NightyNightmare),
            "The three loose-audio games are not staged.");

        var expected = new Dictionary<AweGame, int>
        {
            // Movie and LCP also carry one root-level music.wav beyond their .sbv dialogue sets.
            [AweGame.Movie] = 2206,
            [AweGame.LightsCameraPants] = 1845,
            [AweGame.NightyNightmare] = 247,
        };

        var total = 0;
        foreach (var (game, count) in expected)
        {
            var build = paths.Build(game)!;
            var loose = AudioCatalog.Scan(
                build.InstalledDir, TestContext.Current.CancellationToken)
                .Single(source => source.IsLooseFiles);

            Assert.Equal(count, loose.Live.Count);
            Assert.All(loose.Live, item =>
            {
                Assert.Equal(AudioOrigin.LooseFile, item.Origin);
                Assert.False(Path.IsPathRooted(item.RelativePath));
                Assert.Equal(
                    Path.GetFullPath(item.SourcePath),
                    Path.GetFullPath(Path.Combine(build.InstalledDir, item.RelativePath)),
                    ignoreCase: true);
                Assert.NotNull(item.Info);
                Assert.Equal(new FileInfo(item.SourcePath).Length, item.Length);
            });

            total += loose.Live.Count;
        }

        Assert.Equal(4298, total);
    }

    private static string Write(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"awe-audio-catalog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
