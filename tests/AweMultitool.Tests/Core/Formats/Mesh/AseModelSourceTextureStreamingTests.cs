// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises retained ASE companions through bounded source reads, exact provenance and independent ownership.</summary>
public sealed class AseModelSourceTextureStreamingTests
{
    private static readonly Rgba32 Color = new(203, 29, 47, 255);
    private const int SourceReadChunk = 64 * 1024;
    private const long EncodedLimit = 128L * 1024 * 1024;

    /// <summary>Content sniffing handles BMP artwork under PNG names and hashes the whole original, including unknown trailing bytes.</summary>
    /// <param name="seekable">Whether the retained source exposes a seekable cursor or only forward reads.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenamedBitmapPreservesPixelsAndWholeInputDigest(bool seekable)
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var bitmap = Bitmap();
        const long length = 3L * SourceReadChunk + 17;
        var texture = source.Add("game/png/face.png", bitmap, length, null, seekable);

        var result = await PrepareAsync(source, model);

        AssertPixels(Assert.Single(result.Images).CopyContent());
        var state = Assert.Single(result.NativeStates, state => state.Kind == "awt.ase.preview-texture");
        using var details = JsonDocument.Parse(state.PayloadJson);
        Assert.Equal(length, details.RootElement.GetProperty("length").GetInt64());
        Assert.Equal(ExpectedDigest(bitmap, length), details.RootElement.GetProperty("sha256").GetString());
        Assert.Equal(texture.Reference.Path, details.RootElement.GetProperty("path").GetString());
        Assert.NotEqual(Convert.ToHexStringLower(SHA256.HashData(bitmap)), details.RootElement.GetProperty("sha256").GetString());
        var input = Assert.Single(source.Opened, item => item.Reference == texture.Reference).Stream;
        Assert.Equal(length, input.BytesRead);
        Assert.InRange(input.MaximumReadRequest, 1, SourceReadChunk);
        AssertRetiredInputs(source);
    }

    /// <summary>Forward-only companions prepare correctly, while a seekable OMT never scans its unused trailing bytes.</summary>
    /// <param name="container">Whether artwork comes from an OMT canvas rather than an exact PNG companion.</param>
    /// <param name="seekable">Whether the OMT cursor can serve metadata and canvas slices directly.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompanionsPrepareAndRetireEveryAcquiredCursor(bool container, bool seekable)
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var bytes = container ? AseSourceAppearanceFixture.Container("__stream_fixture", "face", Color)
            : AseSourceAppearanceFixture.Png(Color);
        var length = seekable ? 32L * 1024 * 1024 : bytes.Length;
        var texture = source.Add(container ? "game/art.omt" : "game/png/face.png", bytes,
            length, null, seekable);

        var result = await PrepareAsync(source, model);

        var image = Assert.Single(result.Images);
        AssertPixels(image.CopyContent(), container ? 1 : 2);
        Assert.NotNull(Assert.Single(result.Materials).Texture);
        if (!container) Assert.Equal(bytes, image.CopyContent());
        var inputs = source.Opened.Where(item => item.Reference == texture.Reference).ToArray();
        Assert.NotEmpty(inputs);
        Assert.All(inputs, item =>
        {
            if (seekable) Assert.InRange(item.Stream.BytesRead, 1, SourceReadChunk);
            else Assert.Equal(bytes.Length, item.Stream.BytesRead);
            Assert.InRange(item.Stream.MaximumReadRequest, 1, SourceReadChunk);
        });
        AssertRetiredInputs(source);
    }

    /// <summary>Separate successful resolutions charge the same encoded-input budget, including ignored original trailers.</summary>
    [Fact]
    public void SecondCompanionCannotExceedRemainingAggregateSourceBudget()
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var bitmap = Bitmap();
        var first = source.Add("game/png/face.png", bitmap, EncodedLimit / 2, null, seekable: false);
        var second = source.Add("game/png/other.png", bitmap, EncodedLimit / 2 + 1, 1, seekable: false);
        var library = new AseModelSourceTextures(new ModelSourceItem(source, model), TestContext.Current.CancellationToken);

        var accepted = Assert.IsType<ModelTexture>(library.Resolve("face.bmp", TestContext.Current.CancellationToken));
        Assert.Throws<NotSupportedException>(() => library.Resolve("other.bmp", TestContext.Current.CancellationToken));

        AssertPixels(accepted.PngBytes);
        Assert.Equal(EncodedLimit / 2, Assert.Single(source.Opened, item => item.Reference == first.Reference).Stream.BytesRead);
        var rejected = Assert.Single(source.Opened, item => item.Reference == second.Reference).Stream;
        Assert.Equal(EncodedLimit / 2 + 1, rejected.BytesRead);
        Assert.InRange(rejected.MaximumReadRequest, 1, SourceReadChunk);
        AssertRetiredInputs(source);
    }

    /// <summary>Unknown and dishonest catalog lengths cannot bypass the actual encoded-byte cap on a forward-only source.</summary>
    /// <param name="declaredLength">Absent size or a deliberately false one-byte metadata claim.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(1L)]
    public async Task ActualReadLimitRejectsUnknownOrLyingMetadata(long? declaredLength)
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var texture = source.Add("game/png/face.png", Bitmap(), EncodedLimit + 1, declaredLength, seekable: false);

        await Assert.ThrowsAsync<NotSupportedException>(() => PrepareAsync(source, model));

        var input = Assert.Single(source.Opened, item => item.Reference == texture.Reference).Stream;
        Assert.InRange(input.BytesRead, EncodedLimit, EncodedLimit + 1);
        Assert.InRange(input.MaximumReadRequest, 1, SourceReadChunk);
        AssertRetiredInputs(source);
    }

    /// <summary>Cancellation after several spool chunks stops consumption promptly and retires the already acquired input.</summary>
    [Fact]
    public async Task CancellationBetweenSourceChunksRetiresInputAndLeavesSourceBorrowed()
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var texture = source.Add("game/png/face.png", Bitmap(), 16L * 1024 * 1024, null, seekable: false);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.OnRead = (reference, count) =>
        {
            if (reference == texture.Reference && count >= 3L * SourceReadChunk) cancellation.Cancel();
        };

        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            AseModelSourceAppearance.PrepareAsync(new ModelSourceItem(source, model), cancellation.Token).AsTask());

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        var input = Assert.Single(source.Opened, item => item.Reference == texture.Reference).Stream;
        Assert.InRange(input.BytesRead, 3L * SourceReadChunk, 4L * SourceReadChunk);
        Assert.InRange(input.MaximumReadRequest, 1, SourceReadChunk);
        AssertRetiredInputs(source);
    }

    /// <summary>Unused source trailers grow disk-backed input storage without growing managed encoded-input buffers.</summary>
    /// <param name="sourceMiB">The virtual retained input size; pixels and returned PNG bytes remain deliberately materialized.</param>
    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void SourceLengthDoesNotDetermineManagedAllocationOrReadChunkSize(int sourceMiB)
    {
        var bitmap = Bitmap();
        using (var warm = new AseTextureStreamingSource())
        {
            var model = AddModel(warm);
            warm.Add("game/png/face.png", bitmap, bitmap.Length, bitmap.Length);
            Assert.NotNull(new AseModelSourceTextures(new ModelSourceItem(warm, model), TestContext.Current.CancellationToken)
                .Resolve("face.bmp", TestContext.Current.CancellationToken));
        }
        using var source = new AseTextureStreamingSource();
        var original = AddModel(source);
        var length = sourceMiB * 1024L * 1024;
        var texture = source.Add("game/png/face.png", bitmap, length, null, seekable: false);
        var library = new AseModelSourceTextures(new ModelSourceItem(source, original), TestContext.Current.CancellationToken);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var prepared = library.Resolve("face.bmp", TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var result = Assert.IsType<ModelTexture>(prepared);
        Assert.True(allocated < 8L * 1024 * 1024, $"A {sourceMiB} MiB virtual companion allocated {allocated} managed bytes.");
        AssertPixels(result.PngBytes);
        Assert.InRange(result.PngBytes.Length, 1, 64 * 1024);
        var input = Assert.Single(source.Opened, item => item.Reference == texture.Reference).Stream;
        Assert.Equal(length, input.BytesRead);
        Assert.InRange(input.MaximumReadRequest, 1, SourceReadChunk);
        AssertRetiredInputs(source);
    }

    /// <summary>Registers a UV-bearing source whose authored bitmap selects the fixture companion.</summary>
    private static AssetEntry AddModel(AseTextureStreamingSource source) =>
        source.AddText("game/ase/__stream_fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));

    /// <summary>Invokes real retained-source ASE parsing and appearance preparation.</summary>
    private static async Task<ModelDocument> PrepareAsync(AseTextureStreamingSource source, AssetEntry entry) =>
        await AseModelSourceAppearance.PrepareAsync(new ModelSourceItem(source, entry), TestContext.Current.CancellationToken);

    /// <summary>Creates a small ordinary BMP independently of the production texture reader.</summary>
    private static byte[] Bitmap()
    {
        using var image = new Image<Rgba32>(2, 1, Color);
        using var output = new MemoryStream();
        image.SaveAsBmp(output);
        return output.ToArray();
    }

    /// <summary>Hashes the complete virtual input independently with fixed scratch space, including its opaque trailer.</summary>
    private static string ExpectedDigest(byte[] prefix, long length)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(prefix);
        Span<byte> padding = stackalloc byte[4096];
        padding.Fill(0xA5);
        for (var remaining = length - prefix.Length; remaining > 0; remaining -= Math.Min(remaining, padding.Length))
            hash.AppendData(padding[..(int)Math.Min(remaining, padding.Length)]);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Validates actual decoded output independently of encoded representation and source filename.</summary>
    private static void AssertPixels(byte[] png, int expectedWidth = 2)
    {
        using var image = Image.Load<Rgba32>(png);
        Assert.Equal(expectedWidth, image.Width);
        Assert.Equal(1, image.Height);
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++) Assert.Equal(Color, image[x, y]);
    }

    /// <summary>Every acquired cursor belongs to preparation, while source lifetime remains the caller's responsibility.</summary>
    private static void AssertRetiredInputs(AseTextureStreamingSource source)
    {
        Assert.False(source.Disposed);
        Assert.NotEmpty(source.Opened);
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposed));
    }
}
