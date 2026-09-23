using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Tests.Core.Browsing;

namespace AweMultitool.Tests.Core.Formats.Images;

/// <summary>Checks DDS header identification through file streams without retaining or copying encoded payloads.</summary>
public sealed class LooseImageDdsStreamTests
{
    /// <summary>The generous allocation allowance remains well below the fixture's two-megabyte encoded suffix.</summary>
    private const long MaximumIdentificationAllocation = 512 * 1024;

    /// <summary>Preserves the existing byte reader's dimensions, depth and declared alpha for supported DDS layouts.</summary>
    /// <param name="bits">The surface's declared pixel depth.</param>
    /// <param name="hasAlpha">Whether the surface declares an alpha mask.</param>
    [Theory]
    [InlineData(32, true)]
    [InlineData(32, false)]
    [InlineData(8, true)]
    public void StreamIdentificationMatchesDdsHeaderMetadata(int bits, bool hasAlpha)
    {
        var bytes = CabinetThumbnailImages.Dds();
        if (bits == 8)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), 0x2);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(88), 8);
            bytes.AsSpan(92, 12).Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), 0xFF);
        }
        else if (!hasAlpha)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), 0x40);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), 0);
        }

        WithDdsFile(bytes, path =>
        {
            var expected = DdsFile.ReadInfo(bytes, Path.GetFileName(path));
            var actual = Assert.IsType<CanvasInfo>(LooseImageFile.Identify(path));
            Assert.Equal(new CanvasInfo(expected.Width, expected.Height, expected.Depth,
                expected.HasAlpha ? TransparencyKind.AlphaChannel : TransparencyKind.None), actual);
            Assert.Equal(bits, actual.Depth);
            Assert.Equal(hasAlpha, actual.HasTransparency);
        });
    }

    /// <summary>Incomplete signatures and headers remain unidentified and release the caller's unchanged file.</summary>
    /// <param name="length">The prefix ending before the complete 128-byte DDS header.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(127)]
    public void TruncatedDdsPrefixHasNoMetadata(int length)
    {
        WithDdsFile(CabinetThumbnailImages.Dds()[..length], path => Assert.Null(LooseImageFile.Identify(path)));
    }

    /// <summary>A small valid header with a real encoded suffix does not cause identification to allocate the whole file.</summary>
    [Fact]
    public void IdentificationAllocationDoesNotScaleWithEncodedSuffix()
    {
        var header = CabinetThumbnailImages.Dds();
        var bytes = new byte[header.Length + 2 * 1024 * 1024];
        header.CopyTo(bytes, 0);
        bytes[^1] = 0x5A;

        WithDdsFile(bytes, path =>
        {
            for (var attempt = 0; attempt < 3; attempt++)
                Assert.NotNull(LooseImageFile.Identify(path));

            var before = GC.GetAllocatedBytesForCurrentThread();
            var identified = LooseImageFile.Identify(path);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            var info = Assert.IsType<CanvasInfo>(identified);
            Assert.Equal((1, 1, 32), (info.Width, info.Height, info.Depth));
            Assert.Equal(TransparencyKind.AlphaChannel, info.Transparency);
            Assert.InRange(allocated, 0, MaximumIdentificationAllocation);
        });
    }

    /// <summary>Owns one mislabeled DDS file and verifies exclusive reopening and exact contents after identification.</summary>
    /// <param name="bytes">The small authored surface or bounded suffix fixture.</param>
    /// <param name="inspect">The synchronous metadata assertions, including any isolated allocation measurement.</param>
    private static void WithDdsFile(byte[] bytes, Action<string> inspect)
    {
        var directory = Directory.CreateTempSubdirectory("awt-dds-stream-");
        var path = Path.Combine(directory.FullName, "surface.png");
        try
        {
            File.WriteAllBytes(path, bytes);
            inspect(path);
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(bytes.LongLength, exclusive.Length);
            var retained = new byte[bytes.Length];
            exclusive.ReadExactly(retained);
            Assert.Equal(bytes, retained);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory.FullName);
        }
    }
}
