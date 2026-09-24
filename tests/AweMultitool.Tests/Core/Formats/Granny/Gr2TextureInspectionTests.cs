// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks original Granny 2 image constituents independently of successful pixel decoding.</summary>
public sealed class Gr2TextureInspectionTests
{
    /// <summary>Both established pixel member names preserve all images and original mip bytes in order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllImagesAndMipsRemainOwnedOriginalConstituents(bool usePixelBytes)
    {
        byte[][] first = [Gr2MipTextureFixture.Raw(4, 2, 255, 0, 0), Gr2MipTextureFixture.Raw(2, 1, 0, 255, 0, 16)];
        byte[][] second = [Gr2MipTextureFixture.Raw(4, 2, 0, 0, 255, 32)];
        var texture = Gr2MipTextureFixture.CreateImages(1, 4, 2, [first, second], usePixelBytes);

        var images = Gr2TextureInspection.Read(texture, "fallback", "source-occurrence:7", TestContext.Current.CancellationToken);

        Assert.Equal(3, images.Count);
        AssertOriginal(images[0], first[0], 0, 0);
        AssertOriginal(images[1], first[1], 0, 1);
        AssertOriginal(images[2], second[0], 1, 0);
        Assert.Equal(4, images[0].Source!.Descriptor.Width);
        Assert.Equal(2, images[0].Source!.Descriptor.Height);
        Assert.Null(images[1].Source!.Descriptor.Width);
        Assert.Null(images[1].Source!.Descriptor.Height);
        Assert.Equal(1, Assert.Single(images[1].Source!.Descriptor.MipLevels).Level);
        Assert.Equal("source-occurrence:7", images[1].Source!.Location!.SourceIdentity);
        Assert.Equal("texture:0:1024/image:0/mip:1", images[1].Source!.Location!.ElementIdentity);
        Assert.Null(images[1].Source!.Location!.ByteOffset);
        using var metadata = JsonDocument.Parse(images[0].ExtrasJson!);
        var root = metadata.RootElement;
        Assert.Equal(1024, root.GetProperty("textureAddress").GetProperty("offset").GetInt32());
        Assert.Equal(2, root.GetProperty("imagesMember").GetProperty("count").GetInt32());
        Assert.Equal(2, root.GetProperty("mipLevelsMember").GetProperty("count").GetInt32());
        Assert.Equal(16, root.GetProperty("declaredStride").GetInt32());
        Assert.Equal([0, 8, 16, 24], root.GetProperty("layout").GetProperty("shiftForComponent").EnumerateArray().Select(item => item.GetInt32()));
        Assert.Equal([8, 8, 8, 8], root.GetProperty("layout").GetProperty("bitsForComponent").EnumerateArray().Select(item => item.GetInt32()));
        Assert.Equal(4, root.GetProperty("layout").GetProperty("bytesPerPixel").GetInt32());
        Assert.IsAssignableFrom<IList<SceneImage>>(images);
        Assert.Throws<NotSupportedException>(() => ((IList<SceneImage>)images).Clear());
    }

    /// <summary>Recognized compressed payloads remain exact blocks instead of being decompressed or repackaged.</summary>
    [Fact]
    public void S3tcPayloadRetainsCompressionCodeAndHash()
    {
        var block = Gr2MipTextureFixture.Dxt3(3, 2, 0x07e0);
        var texture = Gr2MipTextureFixture.Create(2, 3, 2, [block]);
        var image = Assert.Single(Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
        AssertOriginal(image, block, 0, 0);
        Assert.Equal("2", image.Source!.Descriptor.PixelFormatCode);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(2, metadata.RootElement.GetProperty("declaredSubFormat").GetInt32());
    }

    /// <summary>Unsupported encodings and malformed known pixel bodies are inspected without running their decoders.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(317)]
    public void MalformedOrUnknownPayloadIsRetainedWithoutOpacityClaims(int encoding)
    {
        byte[] bytes = [0xde, 0xad, 0x00];
        var texture = Gr2MipTextureFixture.Create(encoding, 256, 128, [bytes], lastStride: -9);
        var image = Assert.Single(Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
        AssertOriginal(image, bytes, 0, 0);
        Assert.Equal(SceneAlphaMeaning.Unknown, image.Source!.Descriptor.AlphaMeaning);
        Assert.Equal(SceneTextureChannels.Unknown, image.Source!.Descriptor.Channels);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(-9, metadata.RootElement.GetProperty("declaredStride").GetInt32());
    }

    /// <summary>Absent images, absent mips and an absent pixel field all create explicit missing source rows.</summary>
    [Theory]
    [InlineData("images")]
    [InlineData("mips")]
    [InlineData("pixels")]
    public void MissingContentIsNeverSilentlyDropped(string absent)
    {
        var texture = absent switch
        {
            "images" => Gr2MipTextureFixture.CreateImages(1, 1, 1, []),
            "mips" => Gr2MipTextureFixture.Create(1, 1, 1, []),
            _ => Gr2MipTextureFixture.CreateImages(1, 1, 1, [new byte[][] { [1, 2, 3] }], omitPixels: true)
        };
        var image = Assert.Single(Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
        Assert.NotNull(image.Source);
        Assert.Null(image.Source.Original);
        Assert.False(string.IsNullOrWhiteSpace(image.Source.MissingReason));
        Assert.Null(image.Source.StandardPayload);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(image.Source.MissingReason, metadata.RootElement.GetProperty("missingReason").GetString());
        if (absent == "pixels")
            Assert.Equal(SceneTextureMipPresence.Missing, Assert.Single(image.Source.Descriptor.MipLevels).Presence);
    }

    /// <summary>A declared empty payload remains an authored empty byte sequence, distinct from an absent field.</summary>
    [Fact]
    public void EmptyPayloadIsPreservedWithItsEmptyHash()
    {
        var texture = Gr2MipTextureFixture.Create(1, 1, 1, [Array.Empty<byte>()]);
        var image = Assert.Single(Gr2TextureInspection.Read(texture, "fallback", null, 0, TestContext.Current.CancellationToken));
        AssertOriginal(image, [], 0, 0);
        Assert.Null(image.Source!.MissingReason);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.True(metadata.RootElement.GetProperty("pixelPayloadEmpty").GetBoolean());
    }

    /// <summary>Authored levels outside the legacy decoder's limit are retained with an explicit unsupported marker.</summary>
    [Fact]
    public void ExcessMipsRemainInspectableWithoutInventedDimensions()
    {
        var levels = Enumerable.Range(0, 32).Select(index => new[] { (byte)index }).ToArray();
        var texture = Gr2MipTextureFixture.Create(1, 1, 1, levels);
        var images = Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken);
        Assert.Equal(32, images.Count);
        AssertOriginal(images[31], levels[31], 0, 31);
        Assert.Null(images[31].Source!.Descriptor.Width);
        Assert.Equal(31, Assert.Single(images[31].Source!.Descriptor.MipLevels).Level);
        using var metadata = JsonDocument.Parse(images[31].ExtrasJson!);
        Assert.True(metadata.RootElement.GetProperty("unsupportedLegacyMipOrdinal").GetBoolean());
    }

    /// <summary>Invalid dimension declarations stay in metadata without being normalized into positive dimensions.</summary>
    [Fact]
    public void InvalidDimensionsRemainExplicit()
    {
        var texture = Gr2MipTextureFixture.Create(1, -1, 0, [[1]]);
        var image = Assert.Single(Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
        Assert.Null(image.Source!.Descriptor.Width);
        Assert.Null(image.Source!.Descriptor.Height);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(-1, metadata.RootElement.GetProperty("declaredWidth").GetInt32());
        Assert.Equal(0, metadata.RootElement.GetProperty("declaredHeight").GetInt32());
    }

    /// <summary>Every original constituent contributes to the byte budget before any owned payload is published.</summary>
    [Fact]
    public void RemainingBudgetIncludesAllImagesAndLevels()
    {
        var texture = Gr2MipTextureFixture.CreateImages(3, 1, 1, [new byte[][] { [1, 2], [3] }, new byte[][] { [4, 5] }]);
        var error = Assert.Throws<NotSupportedException>(() =>
            Gr2TextureInspection.Read(texture, "fallback", null, 4, TestContext.Current.CancellationToken));
        Assert.Contains("budget", error.Message, StringComparison.Ordinal);
        Assert.Equal(3, Gr2TextureInspection.Read(texture, "fallback", null, 5, TestContext.Current.CancellationToken).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Gr2TextureInspection.Read(texture, "fallback", null, -1, TestContext.Current.CancellationToken));
    }

    /// <summary>Table count admission does not require touching every pixel record or allocating any decoded data.</summary>
    [Fact]
    public void ExcessTableCountIsRejectedBeforeTraversal()
    {
        var empty = Array.Empty<byte[]>();
        var images = Enumerable.Repeat<IReadOnlyList<byte[]>>(empty, Gr2TextureInspection.MaximumEntries + 1).ToArray();
        var texture = Gr2MipTextureFixture.CreateImages(1, 1, 1, images);
        var error = Assert.Throws<NotSupportedException>(() =>
            Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
        Assert.Contains("65,536", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The returned payload and metadata do not borrow mutable source section storage.</summary>
    [Fact]
    public void OwnershipSurvivesSourceSectionMutation()
    {
        var texture = Gr2MipTextureFixture.Create(1, 1, 1, [[4, 5, 6, 7]]);
        var image = Assert.Single(Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
        var before = image.ExtrasJson;
        Assert.True(MemoryMarshal.TryGetArray(texture.Tree.File.Sections[0].Data, out var storage));
        storage.AsSpan().Clear();
        AssertOriginal(image, [4, 5, 6, 7], 0, 0);
        Assert.Equal(before, image.ExtrasJson);
    }

    /// <summary>Malformed reflected counts fail as invalid source data instead of being disguised as absent pixels.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void InvalidPixelTableIsRejected(int count)
    {
        var texture = Gr2MipTextureFixture.Create(1, 1, 1, [[1]]);
        var mip = texture["Images"].ReadObjects()[0]!["MIPLevels"].ReadObjects()[0]!;
        var address = mip["Pixels"].Address;
        Assert.True(MemoryMarshal.TryGetArray(texture.Tree.File.Sections[address.Section].Data, out var storage));
        BinaryPrimitives.WriteInt32LittleEndian(storage.AsSpan(address.Offset, sizeof(int)), count);
        Assert.Throws<InvalidDataException>(() =>
            Gr2TextureInspection.Read(texture, "fallback", null, TestContext.Current.CancellationToken));
    }

    /// <summary>A canceled request rejects before even a malformed table can be inspected.</summary>
    [Fact]
    public void CancellationPrecedesTraversal()
    {
        var texture = Gr2MipTextureFixture.Create(1, 1, 1, [[1]]);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Gr2TextureInspection.Read(texture, "fallback", null, canceled.Token));
    }

    /// <summary>Unbounded source labels cannot be duplicated across retained per-mip metadata.</summary>
    [Fact]
    public void SourceIdentityLengthIsBounded()
    {
        var texture = Gr2MipTextureFixture.Create(1, 1, 1, [[1]]);
        Assert.Throws<NotSupportedException>(() =>
            Gr2TextureInspection.Read(texture, "fallback", new string('x', 65_537), TestContext.Current.CancellationToken));
    }

    /// <summary>Requires exact bytes, identity and source-only form without accepting a valid-looking PNG surrogate.</summary>
    private static void AssertOriginal(SceneImage image, byte[] expected, int imageOrdinal, int mipOrdinal)
    {
        Assert.Equal(0, image.ByteLength);
        Assert.Empty(image.MipLevels);
        Assert.NotNull(image.Source);
        Assert.Equal("awt.gr2.texture-mip", image.Source.Container);
        Assert.NotNull(image.Source.Original);
        Assert.Equal(expected, image.Source.Original.CopyContent());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected)), image.Source.Original.Sha256);
        Assert.Null(image.Source.StandardPayload);
        Assert.Null(image.Source.Derivation);
        Assert.Empty(image.Source.DisplayTransforms);
        Assert.Throws<InvalidOperationException>(image.CopyContent);
        using var metadata = JsonDocument.Parse(image.ExtrasJson!);
        Assert.Equal(imageOrdinal, metadata.RootElement.GetProperty("imageOrdinal").GetInt32());
        Assert.Equal(mipOrdinal, metadata.RootElement.GetProperty("mipOrdinal").GetInt32());
    }
}
