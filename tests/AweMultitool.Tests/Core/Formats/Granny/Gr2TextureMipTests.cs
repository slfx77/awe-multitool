using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks reader-facing authored mip preservation, admission, and native model adaptation.</summary>
public sealed class Gr2TextureMipTests
{
    private static readonly int[] Shifts = [0, 8, 16, 24];
    private static readonly int[] Bits = [8, 8, 8, 8];

    /// <summary>Both reflected pixel field spellings retain distinct authored colors and the unchanged top-level PNG.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RawLevelsPreserveAuthoredColorsAndBaseExtraction(bool usePixelBytes)
    {
        var levels = RawLevels();
        var texture = Assert.IsType<ModelTexture>(Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(1, 5, 3, levels, usePixelBytes), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
        var original = Gr2TextureDecoder.DecodeRaw("authored", 5, 3, 20, 4, Shifts, Bits, levels[0],
            TestContext.Current.CancellationToken);

        Assert.Equal(original.PngBytes, texture.PngBytes);
        Assert.Equal("authored", texture.Name);
        Assert.False(texture.HasTransparency);
        Assert.False(texture.HasSoftAlpha);
        Assert.Collection(texture.MipLevels,
            level => AssertLevel(level, 2, 1, levels[1]),
            level => AssertLevel(level, 1, 1, levels[2]));
    }

    /// <summary>Compressed edge blocks use floor-halved image dimensions instead of repeating the top mip.</summary>
    [Fact]
    public void S3tcLevelsPreserveAuthoredColorsAndBaseExtraction()
    {
        byte[][] levels =
        [
            Gr2MipTextureFixture.Dxt3(5, 3, 0xf800),
            Gr2MipTextureFixture.Dxt3(2, 1, 0x07e0),
            Gr2MipTextureFixture.Dxt3(1, 1, 0x001f)
        ];
        var texture = Assert.IsType<ModelTexture>(Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(2, 5, 3, levels), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
        var original = Gr2TextureDecoder.DecodeS3tc("authored", 5, 3, 2, levels[0],
            TestContext.Current.CancellationToken);
        Assert.Equal(original.PngBytes, texture.PngBytes);
        Assert.Collection(texture.MipLevels,
            level => AssertLevel(level, 2, 1, Gr2MipTextureFixture.Raw(2, 1, 0, 255, 0)),
            level => AssertLevel(level, 1, 1, Gr2MipTextureFixture.Raw(1, 1, 0, 0, 255)));
    }

    /// <summary>A partial authored chain remains partial; no new levels or colors are synthesized.</summary>
    [Fact]
    public void PartialChainDoesNotInventTerminalLevels()
    {
        var texture = Assert.IsType<ModelTexture>(Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(1, 5, 3, RawLevels()[..2]), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
        AssertLevel(Assert.Single(texture.MipLevels), 2, 1, RawLevels()[1]);
    }

    /// <summary>Every level must have the exact stored payload before the first image can be decoded.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TruncatedLowerLevelIsRejected(int encoding)
    {
        byte[][] levels = encoding == 1 ? RawLevels() :
            [Gr2MipTextureFixture.Dxt3(5, 3, 0xf800), Gr2MipTextureFixture.Dxt3(2, 1, 0x07e0)];
        levels[^1] = levels[^1][..^1];
        Assert.Throws<InvalidDataException>(() => Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(encoding, 5, 3, levels), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Missing, overlong, or malformed raw chains fail explicitly rather than accepting only mip zero.</summary>
    [Fact]
    public void MalformedChainsAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(1, 5, 3, []), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(1, 1, 1, [RawLevels()[2], RawLevels()[2]]), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<InvalidDataException>(() => Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(1, 5, 3, RawLevels(), lastStride: 3), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>The aggregate RGBA budget includes every level and is checked before payload decoding.</summary>
    [Fact]
    public void AggregateBudgetIsCheckedBeforeAnyPixelAllocation()
    {
        var texture = Gr2MipTextureFixture.Create(1, 5, 3, RawLevels());
        var error = Assert.Throws<InvalidDataException>(() => Gr2TextureDecoder.Decode(texture, "fallback", 71,
            TestContext.Current.CancellationToken));
        Assert.Contains("budget", error.Message, StringComparison.Ordinal);
        Assert.NotNull(Gr2TextureDecoder.Decode(texture, "fallback", 72, TestContext.Current.CancellationToken));
        var oversized = Gr2MipTextureFixture.Create(1, 4096, 4096, [RawLevels()[2]]);
        error = Assert.Throws<InvalidDataException>(() => Gr2TextureDecoder.Decode(oversized, "fallback", 1,
            TestContext.Current.CancellationToken));
        Assert.Contains("budget", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Cancellation is honored before reflected admission and both direct decoding routes.</summary>
    [Fact]
    public void CanceledDecodeDoesNotProduceAnyTexture()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var texture = Gr2MipTextureFixture.Create(1, 5, 3, RawLevels());
        Assert.Throws<OperationCanceledException>(() => Gr2TextureDecoder.Decode(
            texture, "fallback", cancellationToken: canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2TextureDecoder.DecodeRaw(
            "raw", 1, 1, 4, 4, Shifts, Bits, RawLevels()[2], canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2TextureDecoder.DecodeS3tc(
            "s3tc", 1, 1, 2, Gr2MipTextureFixture.Dxt3(1, 1, 0xf800), canceled.Token));
        Assert.Throws<OperationCanceledException>(() => GrannyTextureExporter.FromGranny2(texture.Tree, canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2ModelBuilder.Build(texture.Tree, "canceled", cancellationToken: canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2ModelBuilder.Build(texture.Tree, texture.Tree, "canceled",
            cancellationToken: canceled.Token));
    }

    /// <summary>Only authored lower levels change native sampler policy; wrapping and the PNG base remain intact.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NativeAdapterRetainsLevelsAndEnablesMipsOnlyWhenAuthored(bool mipmapped, bool repeat)
    {
        var levels = RawLevels();
        var texture = Assert.IsType<ModelTexture>(Gr2TextureDecoder.Decode(
            Gr2MipTextureFixture.Create(1, 5, 3, mipmapped ? levels : levels[..1]), "fallback",
            cancellationToken: TestContext.Current.CancellationToken));
        var model = Model(texture, repeat);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(model, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var image = Assert.Single(scene.Images);
        Assert.Equal(texture.PngBytes, image.CopyContent());
        Assert.Equal(texture.MipLevels.Count, image.MipLevels.Count);
        for (var index = 0; index < texture.MipLevels.Count; index++)
            Assert.Equal(texture.MipLevels[index].CopyContent(), image.MipLevels[index].CopyContent());
        var sampler = Assert.Single(scene.Samplers);
        Assert.Equal(mipmapped ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic, sampler.MinFilter);
        Assert.Equal(SceneTextureFilter.Automatic, sampler.MagFilter);
        Assert.Equal(repeat ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge, sampler.WrapU);
        Assert.Equal(sampler.WrapU, sampler.WrapV);
    }

    /// <summary>Returns distinguishable levels whose lower alpha must not change base extraction's transparency flags.</summary>
    private static byte[][] RawLevels() =>
    [
        Gr2MipTextureFixture.Raw(5, 3, 255, 0, 0),
        Gr2MipTextureFixture.Raw(2, 1, 0, 255, 0, 64),
        Gr2MipTextureFixture.Raw(1, 1, 0, 0, 255, 0)
    ];

    /// <summary>Checks dimensions and decoded authored pixels rather than merely a valid PNG header.</summary>
    private static void AssertLevel(SceneImageMipLevel level, int width, int height, byte[] expected)
    {
        Assert.Equal(width, level.Width);
        Assert.Equal(height, level.Height);
        var decoded = LooseImageFile.Decode(level.CopyContent(), "level.png");
        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(expected, decoded.Rgba);
    }

    /// <summary>Creates one admitted unlit textured triangle with no application or GPU dependencies.</summary>
    private static LegacyModelDocument Model(ModelTexture texture, bool repeat)
    {
        var model = new LegacyModelDocument { Name = "mip fixture", SourceKind = ModelSourceKind.Granny2 };
        model.Textures.Add(texture);
        model.Materials.Add(new RenderMaterial { Name = "authored", Unlit = true, TextureIndex = 0, RepeatTexture = repeat });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        model.Meshes.Add(mesh);
        model.Nodes.Add(new ModelNode { Name = "triangle", MeshIndex = 0 });
        return model;
    }
}
