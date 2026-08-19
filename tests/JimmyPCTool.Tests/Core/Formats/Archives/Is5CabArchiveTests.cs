using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using JimmyPCTool.Core.Formats.Archives.InstallShield;
using JimmyPCTool.Tests.Helpers;
using Xunit;

namespace JimmyPCTool.Tests.Core.Formats.Archives;

public sealed class Is5CabArchiveTests(TestPaths paths)
{
    [Fact]
    public void RejectsNonCabinetData()
    {
        Assert.False(Is5CabArchive.IsIs5Cab("not a cab"u8));
        Assert.False(Is5CabArchive.IsIs5Cab([]));
    }

    /// <summary>
    /// The block chain is the part most likely to be got wrong: each block is an independent DEFLATE
    /// stream, so a decoder that assumes a shared window corrupts everything after the first block.
    /// This fixture is synthetic, so it runs without the copyrighted corpus.
    /// </summary>
    [Fact]
    public void InflatesAMultiBlockChain()
    {
        var expected = new byte[5000];
        for (var i = 0; i < expected.Length; i++)
        {
            expected[i] = (byte)(i * 7);
        }

        var stored = new MemoryStream();
        var offset = 0;
        foreach (var blockSize in new[] { 1000, 2500, 1500 })
        {
            var block = Deflate(expected.AsSpan(offset, blockSize));
            var length = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)block.Length);
            stored.Write(length);
            stored.Write(block);
            offset += blockSize;
        }

        var actual = Is5CabArchive.InflateBlockChain(stored.ToArray(), expected.Length, "synthetic");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ReportsATruncatedChainRatherThanReturningShortData()
    {
        var payload = Encoding.ASCII.GetBytes("hello world");
        var block = Deflate(payload);
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)block.Length);

        var stored = new MemoryStream();
        stored.Write(length);
        stored.Write(block);

        // Claim twice as much data as the single block can produce.
        var ex = Assert.Throws<InvalidDataException>(
            () => Is5CabArchive.InflateBlockChain(stored.ToArray(), payload.Length * 2, "truncated"));
        Assert.Contains("truncated", ex.Message, StringComparison.Ordinal);
    }

    [CorpusFact]
    public void EveryCabinetFileDecodesToItsDeclaredSize()
    {
        Assert.SkipUnless(paths.BuildDir is not null && Directory.Exists(paths.BuildDir),
            "Sample corpus not present.");

        var headerPath = Path.Combine(paths.BuildDir!, "DATA1.HDR");
        Assert.SkipUnless(File.Exists(headerPath), "DATA1.HDR not extracted.");

        var entries = Is5CabArchive.GetFileList(File.ReadAllBytes(headerPath));
        Assert.Equal(524, entries.Count);

        using var data = File.OpenRead(Is5CabArchive.FindDataVolume(headerPath));
        foreach (var entry in entries)
        {
            var bytes = Is5CabArchive.ReadEntry(data, entry);
            Assert.Equal(entry.Size, bytes.Length);
        }
    }

    private static byte[] Deflate(ReadOnlySpan<byte> input)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(input);
        }

        return output.ToArray();
    }
}
