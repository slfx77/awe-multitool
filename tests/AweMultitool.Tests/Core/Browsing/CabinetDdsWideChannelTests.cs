using System.Buffers.Binary;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Verifies wide DDS channel normalization in the native reader and the actual archive thumbnail path.</summary>
public sealed class CabinetDdsWideChannelTests
{
    /// <summary>Wide contiguous masks preserve endpoint and midpoint pixels without multiplication overflow or zero division.</summary>
    /// <param name="bits">The declared red channel width; the remaining channel masks are absent.</param>
    /// <param name="sample">An independently selected minimum, upper midpoint or maximum source value.</param>
    /// <param name="expectedRed">The expected floor-normalized eight-bit red channel.</param>
    [Theory]
    [InlineData(25, "minimum", 0)]
    [InlineData(25, "midpoint", 127)]
    [InlineData(25, "maximum", 255)]
    [InlineData(31, "minimum", 0)]
    [InlineData(31, "midpoint", 127)]
    [InlineData(31, "maximum", 255)]
    [InlineData(32, "minimum", 0)]
    [InlineData(32, "midpoint", 127)]
    [InlineData(32, "maximum", 255)]
    public async Task WideMaskPixelsMatchThroughReaderAndCabinet(int bits, string sample, byte expectedRed)
    {
        var payload = CabinetThumbnailImages.Dds();
        var mask = bits == 32 ? uint.MaxValue : (1u << bits) - 1u;
        var raw = sample switch
        {
            "minimum" => 0u,
            "midpoint" => 1u << (bits - 1),
            "maximum" => mask,
            _ => throw new ArgumentException("Unknown fixture sample.", nameof(sample))
        };
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(92), mask);
        payload.AsSpan(96, 12).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(128), raw);
        byte[] expected = [expectedRed, 255, 255, 255];
        var decoded = DdsFile.Parse(payload);
        Assert.Equal((1, 1), (decoded.Width, decoded.Height));
        Assert.Equal(expected, decoded.Rgba);

        using var fixture = new CabinetFixture(("wide.dds", payload, false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var actual = new ArchiveImageThumbnailProducer(source, null).Produce(source.Catalog[0].Reference, 1,
            TestContext.Current.CancellationToken);
        Assert.NotNull(actual);
        Assert.Equal((1, 1), (actual.Width, actual.Height));
        Assert.Equal(expected, actual.Pixels.ToArray());
    }
}
