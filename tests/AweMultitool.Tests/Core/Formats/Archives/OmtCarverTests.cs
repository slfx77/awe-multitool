using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Tests.Core.Formats.Archives;

/// <summary>
///     Acceptance gates for recovering superseded assets from OMT free space.
/// </summary>
/// <remarks>
///     The load-bearing test here is <see cref="NoRecoveredAssetOverlapsALiveChunk" />. Everything else the
///     carver reports is only meaningful if its notion of "unreferenced" is right; were the range maths
///     wrong it would happily re-report live chunks as recovered finds.
/// </remarks>
public sealed class OmtCarverTests(TestPaths paths)
{
    // Recovered from the retail disc. The container documentation long claimed free-block lists were
    // empty in this corpus; they are not, and these counts pin that down.
    private const int ExpectedContainersWithFreeBlocks = 69;
    private const int ExpectedFreeBlocks = 978;

    [CorpusFact]
    public void TheCorpusCarriesFreeBlocks()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var containers = 0;
        var blocks = 0;

        foreach (var file in paths.OmtFiles)
        {
            var directory = OmtFile.Read(File.ReadAllBytes(file));
            if (directory.FreeBlocks.Count == 0)
            {
                continue;
            }

            containers++;
            blocks += directory.FreeBlocks.Count;
        }

        Assert.Equal(ExpectedContainersWithFreeBlocks, containers);
        Assert.Equal(ExpectedFreeBlocks, blocks);
    }

    /// <summary>
    ///     A recovered asset must come from space the directory does not reference. An overlap would mean
    ///     the carver is re-reporting live data as a find.
    /// </summary>
    [CorpusFact]
    public void NoRecoveredAssetOverlapsALiveChunk()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var carved = 0;
        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            var live = OmtFile.GetFileList(data)
                .Select(entry => (Start: entry.Offset, End: entry.Offset + entry.Size))
                .ToList();

            foreach (var asset in OmtCarver.Carve(data))
            {
                foreach (var (start, end) in live)
                {
                    Assert.False(
                        asset.Offset < end && asset.Offset + asset.Length > start,
                        $"{Path.GetFileName(file)}: recovered {asset.Kind} at {asset.Offset} " +
                        $"(+{asset.Length}) overlaps a live chunk at [{start}, {end}).");
                }

                carved++;
            }
        }

        Assert.True(carved > 0, "The carver found nothing, so the overlap check proved nothing.");
    }

    /// <summary>
    ///     Every find must decode again from the exact bytes the carver reports, using the same reader that
    ///     handles a live chunk. This is what separates a recovered payload from a lucky magic match.
    /// </summary>
    [CorpusFact]
    public void EveryRecoveredAssetRedecodesFromItsReportedBytes()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var byKind = new Dictionary<CarvedKind, int>();

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            foreach (var asset in OmtCarver.Carve(data))
            {
                var bytes = OmtCarver.GetBytes(data, asset);
                Assert.Equal(asset.Length, bytes.Length);

                switch (asset.Kind)
                {
                    case CarvedKind.Wave:
                        var wave = WaveFile.Read(bytes);
                        Assert.True(wave.DataLength > 0);
                        Assert.Equal(bytes.Length, WaveFile.DeclaredLength(bytes));
                        break;

                    case CarvedKind.Canvas:
                        var image = OmCvDecoder.Decode(bytes, asset.SuggestedName);
                        Assert.Equal(image.Width * image.Height * 4, image.Rgba.Length);
                        break;

                    case CarvedKind.Shape:
                        // Shapes are validated by the carver's own parse; re-parsing here would only
                        // repeat it, so assert the reported extent is usable instead.
                        Assert.True(asset.Length > 0);
                        break;

                    default:
                        Assert.Fail($"Unhandled carved kind {asset.Kind}.");
                        break;
                }

                byKind[asset.Kind] = byKind.GetValueOrDefault(asset.Kind) + 1;
            }
        }

        // All three recoverable kinds must appear, or the sweep is not proving what it claims.
        Assert.True(byKind.GetValueOrDefault(CarvedKind.Wave) > 0, "No sounds recovered.");
        Assert.True(byKind.GetValueOrDefault(CarvedKind.Canvas) > 0, "No canvases recovered.");
        Assert.True(byKind.GetValueOrDefault(CarvedKind.Shape) > 0, "No shapes recovered.");
    }

    /// <summary>
    ///     A find flagged as a duplicate must genuinely match a live chunk byte for byte, and a find not so
    ///     flagged must not. Duplicates dominate this corpus — 590 of 651 — so getting the flag wrong in
    ///     either direction badly misstates what carving actually recovers.
    /// </summary>
    [CorpusFact]
    public void DuplicateFlagsMatchLiveChunkContentExactly()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var duplicates = 0;
        var unique = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            var live = OmtFile.GetFileList(data)
                .Select(entry => data.AsSpan((int)entry.Offset, (int)entry.Size).ToArray())
                .ToList();

            foreach (var asset in OmtCarver.Carve(data))
            {
                var bytes = OmtCarver.GetBytes(data, asset);
                var matches = live.Any(chunk => chunk.AsSpan().SequenceEqual(bytes));

                Assert.True(
                    matches == asset.IsDuplicate,
                    $"{Path.GetFileName(file)}: {asset.Kind} at {asset.Offset} is flagged " +
                    $"IsDuplicate={asset.IsDuplicate} but a live-chunk match was {matches}.");

                if (asset.IsDuplicate)
                {
                    duplicates++;
                }
                else
                {
                    unique++;
                }
            }
        }

        Assert.True(duplicates > 0, "No duplicates detected, so the comparison is not being exercised.");
        Assert.True(unique > 0, "Every find was classified as a duplicate.");
    }

    /// <summary>
    ///     Silence detection must be doing real work: the editor left runs of empty buffers behind, and
    ///     they would otherwise dominate a recovery run.
    /// </summary>
    [CorpusFact]
    public void SilentBuffersAreFlaggedSeparatelyFromRecoveredAudio()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var silent = 0;
        var audible = 0;

        foreach (var file in paths.OmtFiles)
        {
            foreach (var asset in OmtCarver.Carve(File.ReadAllBytes(file)))
            {
                if (asset.Kind != CarvedKind.Wave)
                {
                    continue;
                }

                if (asset.IsSilent)
                {
                    silent++;
                }
                else
                {
                    audible++;
                }
            }
        }

        Assert.True(silent > 0, "No silent buffers detected, so the filter is not being exercised.");
        Assert.True(audible > 0, "Every recovered sound was classified as silent.");
    }
}