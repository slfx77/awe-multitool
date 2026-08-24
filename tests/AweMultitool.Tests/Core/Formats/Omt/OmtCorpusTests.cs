using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Omt;

/// <summary>
/// Whole-corpus invariants. These are the acceptance gates for the container and canvas formats:
/// they assert exact counts recovered from the retail disc, so a regression in either reader shows up
/// as a count mismatch rather than a silent partial parse.
/// </summary>
public sealed class OmtCorpusTests(TestPaths paths)
{
    // Recovered from the retail CD; see docs/formats/omt-container.md.
    private const int ExpectedOmtFiles = 100;
    private const int ExpectedCanvasChunks = 1614;
    private const int ExpectedWaveChunks = 875;
    private const int ExpectedShapeChunks = 2155;
    private const int ExpectedMaterialChunks = 2183;

    [CorpusFact]
    public void EveryContainerParsesWithTheExpectedChunkCensus()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var files = paths.OmtFiles;
        Assert.Equal(ExpectedOmtFiles, files.Count);

        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var data = File.ReadAllBytes(file);
            Assert.True(OmtFile.IsOmt(data), $"{Path.GetFileName(file)} is not an OMT container.");

            foreach (var entry in OmtFile.GetFileList(data))
            {
                totals[entry.Directory] = totals.GetValueOrDefault(entry.Directory) + 1;

                // Every chunk must lie wholly inside its file.
                Assert.InRange(entry.Offset, 0, data.Length);
                Assert.InRange(entry.Offset + entry.Size, 0, data.Length);
            }
        }

        Assert.Equal(ExpectedCanvasChunks, totals.GetValueOrDefault(OmtFile.CanvasType));
        Assert.Equal(ExpectedWaveChunks, totals.GetValueOrDefault(OmtFile.WaveType));
        Assert.Equal(ExpectedShapeChunks, totals.GetValueOrDefault(OmtFile.ShapeType));
        Assert.Equal(ExpectedMaterialChunks, totals.GetValueOrDefault(OmtFile.MaterialType));
    }

    [CorpusFact]
    public void ChunkNamesAreUniqueWithinEachContainer()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        foreach (var file in paths.OmtFiles)
        {
            var entries = OmtFile.GetFileList(File.ReadAllBytes(file));
            var names = entries.Select(e => e.FullName).ToList();
            Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [CorpusFact]
    public void EveryWaveChunkIsACompleteRiffFile()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var count = 0;
        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            foreach (var entry in OmtFile.GetFileList(data))
            {
                if (entry.Directory != OmtFile.WaveType)
                {
                    continue;
                }

                var payload = data.AsSpan((int)entry.Offset, (int)entry.Size);
                Assert.Equal("RIFF"u8.ToArray(), payload[..4].ToArray());
                Assert.Equal("WAVE"u8.ToArray(), payload.Slice(8, 4).ToArray());
                count++;
            }
        }

        Assert.Equal(ExpectedWaveChunks, count);
    }

    /// <summary>
    /// The canvas acceptance gate: every bitmap must decode to exactly its declared pixel count.
    /// </summary>
    [CorpusFact]
    public void EveryCanvasDecodesToItsDeclaredPixelCount()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var decoded = 0;
        var depths = new Dictionary<int, int>();

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            foreach (var entry in OmtFile.GetFileList(data))
            {
                if (entry.Directory != OmtFile.CanvasType)
                {
                    continue;
                }

                var payload = data.AsSpan((int)entry.Offset, (int)entry.Size);
                var image = OmCvDecoder.Decode(payload, entry.Name);

                Assert.Equal(image.Width * image.Height * 4, image.Rgba.Length);
                depths[image.Depth] = depths.GetValueOrDefault(image.Depth) + 1;
                decoded++;
            }
        }

        Assert.Equal(ExpectedCanvasChunks, decoded);

        // All three pack modes must be exercised, or the sweep is not proving what it claims.
        Assert.True(depths.ContainsKey(8), "No 8-bit canvases decoded.");
        Assert.True(depths.ContainsKey(16), "No 16-bit canvases decoded.");
        Assert.True(depths.ContainsKey(32), "No 32-bit canvases decoded.");
    }
}
