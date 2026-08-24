using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>
/// Whole-corpus acceptance gates for the RIFF reader. Counts are recovered from the retail disc, so a
/// regression shows up as a census mismatch rather than a silent partial parse.
/// </summary>
public sealed class WaveCorpusTests(TestPaths paths)
{
    private const int ExpectedWaveChunks = 875;
    private const int ExpectedPcmChunks = 874;
    private const int ExpectedMpegChunks = 1;
    private const int ExpectedLoopedChunks = 50;
    private const int ExpectedInfoChunks = 272;
    private const int ExpectedCuedChunks = 9;

    /// <summary>Total playing time, to the nearest second, across every sound in the game.</summary>
    private const int ExpectedTotalSeconds = 3817;

    [CorpusFact]
    public void EverySoundParsesWithTheExpectedFormatCensus()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var parsed = 0;
        var pcm = 0;
        var mpeg = 0;
        var looped = 0;
        var withInfo = 0;
        var withCues = 0;
        var duration = TimeSpan.Zero;

        foreach (var (payload, name) in EnumerateWaves())
        {
            var wave = WaveFile.Read(payload);
            parsed++;
            duration += wave.Duration;

            switch (wave.Format.Tag)
            {
                case WaveFormatTag.Pcm:
                    pcm++;
                    break;
                case WaveFormatTag.MpegLayer3:
                    mpeg++;
                    break;
                default:
                    Assert.Fail($"'{name}' has unexpected format tag {wave.Format.Tag}.");
                    break;
            }

            Assert.True(wave.Format.SampleRate > 0, $"'{name}' declares a zero sample rate.");
            Assert.True(wave.Format.Channels is 1 or 2, $"'{name}' has {wave.Format.Channels} channels.");
            Assert.True(wave.DataLength > 0, $"'{name}' has an empty data chunk.");

            if (wave.Loops.Count > 0)
            {
                looped++;
            }

            if (wave.Info.Count > 0)
            {
                withInfo++;
            }

            if (wave.Cues.Count > 0)
            {
                withCues++;
            }
        }

        Assert.Equal(ExpectedWaveChunks, parsed);
        Assert.Equal(ExpectedPcmChunks, pcm);
        Assert.Equal(ExpectedMpegChunks, mpeg);
        Assert.Equal(ExpectedLoopedChunks, looped);
        Assert.Equal(ExpectedInfoChunks, withInfo);
        Assert.Equal(ExpectedCuedChunks, withCues);
        Assert.Equal(ExpectedTotalSeconds, (int)duration.TotalSeconds);
    }

    /// <summary>
    /// The RIFF size field must account for the whole chunk. A mismatch would mean the container is
    /// storing something other than a self-contained file, which extraction depends on.
    /// </summary>
    [CorpusFact]
    public void EverySoundDeclaresItsOwnLengthExactly()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        foreach (var (payload, name) in EnumerateWaves())
        {
            Assert.True(
                WaveFile.DeclaredLength(payload) == payload.Length,
                $"'{name}' declares {WaveFile.DeclaredLength(payload)} bytes but occupies {payload.Length}.");
        }
    }

    /// <summary>
    /// Every loop point must address real audio. The music relies on these to repeat seamlessly, so a
    /// loop running past the end of the data would be a decoding error rather than a quirk.
    /// </summary>
    [CorpusFact]
    public void EveryLoopPointLiesInsideItsAudio()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var checkedLoops = 0;
        foreach (var (payload, name) in EnumerateWaves())
        {
            var wave = WaveFile.Read(payload);
            foreach (var loop in wave.Loops)
            {
                Assert.True(loop.Start >= 0, $"'{name}' loop starts at {loop.Start}.");
                Assert.True(loop.End > loop.Start, $"'{name}' loop ends at or before its start.");
                Assert.True(
                    loop.End <= wave.FrameCount,
                    $"'{name}' loop ends at frame {loop.End} but the audio holds {wave.FrameCount}.");
                checkedLoops++;
            }
        }

        Assert.Equal(ExpectedLoopedChunks, checkedLoops);
    }

    private IEnumerable<(byte[] Payload, string Name)> EnumerateWaves()
    {
        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            foreach (var entry in OmtFile.GetFileList(data))
            {
                if (entry.Directory == OmtFile.WaveType)
                {
                    yield return (
                        data.AsSpan((int)entry.Offset, (int)entry.Size).ToArray(),
                        $"{Path.GetFileName(file)}/{entry.Name}");
                }
            }
        }
    }
}
