using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using AweMultitool.Core.Formats.Archives.InstallShield;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Archives;

public sealed class InstallShieldCabinetTests(TestPaths paths)
{
    [Fact]
    public void RejectsNonCabinetData()
    {
        Assert.False(InstallShieldCabinet.IsCabinet("not a cab"u8));
        Assert.False(InstallShieldCabinet.IsCabinet([]));
    }

    /// <summary>
    /// The version word is itself versioned: a leading <c>0x01</c> byte selects a nibble field.
    /// Jimmy Neutron ships <c>0x01005201</c> and the later AWE discs <c>0x01007000</c>, and reading
    /// a version-7 header with the version-5 descriptor layout yields plausible directory names
    /// followed by garbage — so the dispatch has to happen before anything else is read.
    /// </summary>
    [Theory]
    [InlineData(0x01005201u, 5)]
    [InlineData(0x01007000u, 7)]
    public void DecodesTheMajorVersionFromTheVersionWord(uint version, int expected)
    {
        var header = new byte[InstallShieldCabinet.CommonHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x28635349);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), version);

        Assert.Equal(expected, InstallShieldCabinet.ReadMajorVersion(header));
    }

    [Fact]
    public void RefusesAVersionItCannotRead()
    {
        var header = new byte[InstallShieldCabinet.CommonHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x28635349);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 0x01003000u);

        var ex = Assert.Throws<InvalidDataException>(() => Is5CabArchive.ReadFileTable(header));
        Assert.Contains("version 5", ex.Message, StringComparison.Ordinal);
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

        var actual = InstallShieldCabinet.InflateBlockChain(stored.ToArray(), expected.Length, "synthetic");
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
            () => InstallShieldCabinet.InflateBlockChain(stored.ToArray(), payload.Length * 2, "truncated"));
        Assert.Contains("truncated", ex.Message, StringComparison.Ordinal);
    }

    [CorpusFact]
    public void EveryCabinetFileDecodesToItsDeclaredSize()
    {
        Assert.SkipUnless(paths.BuildDir is not null && Directory.Exists(paths.BuildDir),
            "Sample corpus not present.");

        var headerPath = Path.Combine(paths.BuildDir!, "DATA1.HDR");
        Assert.SkipUnless(File.Exists(headerPath), "DATA1.HDR not extracted.");

        using var cabinet = InstallShieldCabinet.Open(headerPath);
        Assert.Equal(5, cabinet.MajorVersion);
        Assert.Equal(524, cabinet.Entries.Count);

        foreach (var entry in cabinet.Entries)
        {
            Assert.Equal(entry.Size, cabinet.ReadEntry(entry).Length);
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
