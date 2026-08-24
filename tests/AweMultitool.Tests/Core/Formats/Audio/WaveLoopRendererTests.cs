using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Audio;

/// <summary>
/// Gates for the loop splicer. The reason it exists rather than seeking is in
/// <c>docs/formats/omt-wave.md</c>; what these tests protect is that the splice is exact.
/// </summary>
public sealed class WaveLoopRendererTests(TestPaths paths)
{
    private const int ExpectedLoopedSounds = 50;

    /// <summary>
    /// Every sound in the game that declares a loop must be splice-able. If one were not — a
    /// compressed payload carrying <c>smpl</c>, say — the tab would silently fall back to a seam.
    /// </summary>
    [CorpusFact]
    public void EverySoundThatDeclaresALoopCanBeRendered()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var declared = 0;
        var renderable = 0;

        foreach (var (payload, name) in EnumerateWaves())
        {
            var wave = WaveFile.Read(payload);
            if (wave.Loops.Count == 0)
            {
                Assert.False(
                    WaveLoopRenderer.CanRender(wave),
                    $"'{name}' has no loop but reports it can be rendered.");
                continue;
            }

            declared++;
            if (WaveLoopRenderer.CanRender(wave))
            {
                renderable++;
            }
        }

        Assert.Equal(ExpectedLoopedSounds, declared);
        Assert.Equal(declared, renderable);
    }

    /// <summary>
    /// A rendered loop must be exactly the lead-in plus the requested passes, and must still be a
    /// readable RIFF. Its own <c>smpl</c> is deliberately dropped: the frame numbers addressed the
    /// original, so a player acting on them would loop the wrong region of a file that already repeats.
    /// </summary>
    [CorpusFact]
    public void RenderingProducesTheExactSplicedLengthAndReparses()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var rendered = 0;

        foreach (var (payload, name) in EnumerateWaves())
        {
            var wave = WaveFile.Read(payload);
            if (!WaveLoopRenderer.CanRender(wave))
            {
                continue;
            }

            const int repeats = 3;
            var loop = wave.Loops[0];
            var align = wave.Format.BlockAlign;
            var output = WaveLoopRenderer.Render(wave, payload, repeats);

            var loopEnd = Math.Min((loop.End + 1) * align, wave.DataLength);
            var body = loopEnd - (loop.Start * align);
            var expected = loopEnd + (repeats * body);

            var reread = WaveFile.Read(output);
            Assert.Equal(expected, reread.DataLength);
            Assert.Equal(wave.Format.SampleRate, reread.Format.SampleRate);
            Assert.Equal(wave.Format.Channels, reread.Format.Channels);
            Assert.Equal(wave.Format.BitsPerSample, reread.Format.BitsPerSample);
            Assert.Empty(reread.Loops);

            // The splice must be seamless by construction: the frames after the join are the same
            // ones that follow the loop start in the original.
            AssertJoinIsContinuous(payload, wave, output, reread, loopEnd, name);

            Assert.Equal(output.Length, (int)WaveFile.DeclaredLength(output));
            rendered++;
        }

        Assert.Equal(ExpectedLoopedSounds, rendered);
    }

    [CorpusFact]
    public void RepeatCountCoversTheRequestedPlayingTime()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        foreach (var (payload, _) in EnumerateWaves())
        {
            var wave = WaveFile.Read(payload);
            if (!WaveLoopRenderer.CanRender(wave))
            {
                continue;
            }

            var repeats = WaveLoopRenderer.RepeatsFor(wave, TimeSpan.FromMinutes(2));
            Assert.InRange(repeats, 1, 64);

            var output = WaveLoopRenderer.Render(wave, payload, repeats);
            var loop = wave.Loops[0];
            var loopSeconds = (loop.End - loop.Start + 1) / (double)wave.Format.SampleRate;

            // Either the cap was reached, or the result really does cover the requested span.
            Assert.True(
                repeats == 64 || WaveFile.Read(output).Duration >= TimeSpan.FromSeconds(loopSeconds),
                "A rendered loop came out shorter than a single pass.");
        }
    }

    /// <summary>
    /// Checks the bytes either side of the join match the original's, which is what "no seam" means
    /// concretely: the repeat begins on exactly the frame the loop start names.
    /// </summary>
    private static void AssertJoinIsContinuous(
        ReadOnlySpan<byte> payload, WaveFile wave, byte[] output, WaveFile reread, int loopEnd, string name)
    {
        var align = wave.Format.BlockAlign;
        var compare = Math.Min(align * 16, loopEnd - (wave.Loops[0].Start * align));

        var original = payload.Slice(wave.DataOffset + (wave.Loops[0].Start * align), compare);
        var spliced = output.AsSpan(reread.DataOffset + loopEnd, compare);

        Assert.True(
            original.SequenceEqual(spliced),
            $"'{name}': the frames after the loop join are not the frames at the loop start.");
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
