// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using ModelRoot = SharpGLTF.Schema2.ModelRoot;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks retained Granny loose artwork through bounded input capture, appearance preparation and shared export.</summary>
public sealed class GrannyModelSourceTextureStreamingTests
{
    private const int SourceReadChunk = 64 * 1024;
    private const long EncodedLimit = 128L * 1024 * 1024;
    private static readonly Rgba32 FirstPixel = new(203, 29, 47, 255);
    private static readonly Rgba32 SecondPixel = new(31, 71, 193, 127);

    /// <summary>Opaque trailers use bounded capture while content detection and full original provenance survive misleading names.</summary>
    /// <param name="sourceMiB">Logical source size without allocating an equivalent fixture payload.</param>
    /// <param name="seekable">Whether the original source supports seeks.</param>
    [Theory]
    [InlineData(16, false)]
    [InlineData(32, true)]
    public async Task SourceLengthDoesNotDetermineManagedAllocation(int sourceMiB, bool seekable)
    {
        var bitmap = Artwork("bmp");
        using (var warmSource = new AseTextureStreamingSource())
        {
            var warmModel = AddModel(warmSource);
            warmSource.Add("models/png/art.png", bitmap, bitmap.Length, bitmap.Length);
            using var warmInput = new MemoryStream();
            await using var warmCache = new AseModelReadCache();
            using var warm = new GrannyModelSourceTextures(new(warmModel, warmInput, warmCache), false,
                TestContext.Current.CancellationToken);
            Assert.NotNull(warm.Resolve("art.bmp"));
        }

        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var length = sourceMiB * 1024L * 1024;
        var art = source.Add("models/png/art.png", bitmap, length, null, seekable);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new(model, input, cache), false,
            TestContext.Current.CancellationToken);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = textures.Resolve("C:\\artist\\ART.bmp");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var prepared = Assert.IsType<ModelTexture>(result);
        Assert.True(allocated < 8L * 1024 * 1024,
            $"A {sourceMiB} MiB original companion allocated {allocated} managed bytes.");
        AssertPixels(prepared.PngBytes, softAlpha: false);
        Assert.False(prepared.HasTransparency);
        Assert.False(prepared.HasSoftAlpha);
        Assert.InRange(prepared.PngBytes.Length, 1, SourceReadChunk);
        Assert.Same(prepared, textures.Resolve("art.tga"));
        AssertIdentity(textures.NativeStates, art.Reference, bitmap, length);
        AssertInput(source, art.Reference, length);
        Assert.True(input.CanRead);
    }

    /// <summary>Inspection and appearance share one captured occurrence even if the source's backing bytes subsequently change.</summary>
    /// <param name="inspectFirst">Whether encoded inspection precedes decoded appearance.</param>
    /// <param name="png">Whether output must preserve the original PNG rather than normalize an ordinary bitmap.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task InspectionAndAppearanceUseTheSameCapturedInput(bool inspectFirst, bool png)
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var bytes = Artwork(png ? "png" : "tga");
        var original = bytes.ToArray();
        var art = source.Add(png ? "models/art.png" : "models/art.tga", bytes, bytes.Length, null, seekable: false);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var textures = new GrannyModelSourceTextures(new(model, input, cache), false,
            TestContext.Current.CancellationToken);
        using (textures)
        {
            if (inspectFirst) Assert.Single(textures.Inspect("art.bmp"));
            else Assert.NotNull(textures.Resolve("art.bmp"));
            bytes.AsSpan().Clear();

            var image = Assert.Single(textures.Inspect("ART.bmp"));
            var prepared = Assert.IsType<ModelTexture>(textures.Resolve("ART.bmp"));
            Assert.Equal(original, image.Source!.Original!.CopyContent());
            Assert.Equal(art.Reference, image.Source.Location!.AssetReference);
            AssertPixels(prepared.PngBytes, softAlpha: true);
            Assert.True(prepared.HasTransparency);
            Assert.True(prepared.HasSoftAlpha);
            if (png) Assert.Equal(original, prepared.PngBytes);
            AssertIdentity(textures.NativeStates, art.Reference, original, original.Length);
            AssertInput(source, art.Reference, original.Length);

            textures.Dispose();
            Assert.Equal(original, image.Source.Original.CopyContent());
            AssertPixels(prepared.PngBytes, softAlpha: true);
        }
        Assert.False(source.Disposed);
    }

    /// <summary>Canceling a spool read promptly retires its acquired cursor without taking ownership of the retained source.</summary>
    [Fact]
    public async Task CancellationBetweenCaptureChunksRetiresInput()
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var art = source.Add("models/art.bmp", Artwork("bmp"), 16L * 1024 * 1024, null, seekable: false);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.OnRead = (reference, count) =>
        {
            if (reference == art.Reference && count >= 3L * SourceReadChunk) cancellation.Cancel();
        };
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new(model, input, cache), false, cancellation.Token);

        var failure = Assert.Throws<OperationCanceledException>(() => textures.Resolve("art.png"));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        var cursor = Assert.Single(source.Opened).Stream;
        Assert.InRange(cursor.BytesRead, 3L * SourceReadChunk, 4L * SourceReadChunk);
        Assert.InRange(cursor.MaximumReadRequest, 1, SourceReadChunk);
        Assert.True(cursor.Disposed);
        Assert.False(source.Disposed);
        Assert.True(input.CanRead);
        Assert.Empty(textures.NativeStates);
    }

    /// <summary>Unknown and false catalog lengths cannot bypass the original encoded-input admission limit.</summary>
    /// <param name="declaredLength">Missing metadata or a deliberately understated length.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(1L)]
    public async Task ActualEncodedLengthEnforcesTheCaptureBudget(long? declaredLength)
    {
        using var source = new AseTextureStreamingSource();
        var model = AddModel(source);
        var art = source.Add("models/art.bmp", Artwork("bmp"), EncodedLimit + 1, declaredLength, seekable: false);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.Throws<NotSupportedException>(() => textures.Resolve("art.png"));

        AssertInput(source, art.Reference, EncodedLimit + 1);
        Assert.Empty(textures.NativeStates);
        Assert.True(input.CanRead);
    }

    /// <summary>The real source reader transfers streamed companion pixels and alpha into its owned scene and the registered GLB writer.</summary>
    [Fact]
    public async Task StreamedCompanionSurvivesReaderAndSharedGlbExport()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = new AseTextureStreamingSource();
        var modelBytes = GrannyModelSourceFixture.Encode(GrnModelAppearanceBuilderTests.TexturedModel(embedded: false));
        var model = new ModelSourceItem(source,
            source.Add("models/body.grn", modelBytes, modelBytes.Length, modelBytes.Length));
        var bytes = Artwork("tga");
        var length = 3L * SourceReadChunk + 17;
        var art = source.Add("models/png/art.tga", bytes, length, null, seekable: false);
        using var input = new MemoryStream(modelBytes, writable: false);
        await using var cache = new AseModelReadCache();
        var reader = ModelWorkflow.CreateReaders().GetReader("awt.grn");
        var result = reader.Read(model, new(model, input, cache,
            appOptions: new Dictionary<string, string> { [AseModelUnits.OptionName] = ".01" }), token);
        Assert.True(input.CanRead);
        AssertInput(source, art.Reference, length);
        var scene = result.Document;
        SceneValidation.ValidateStructure(scene, token);
        AssertIdentity(scene.NativeStates, art.Reference, bytes, length);
        Assert.Equal(SceneAlphaMode.Blend, Assert.Single(scene.Materials).AlphaMode);
        Assert.NotNull(scene.Materials[0].Texture);
        AssertPixels(Assert.Single(scene.Images).CopyContent(), softAlpha: true);
        bytes.AsSpan().Clear();
        modelBytes.AsSpan().Clear();

        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var output = Path.Combine(directory.Root, "streamed-granny.glb");
        var writer = new ModelGlbWriter();
        var environment = await writer.PreflightAsync(new Dictionary<string, string>(), token);
        var plan = writer.Plan(scene, environment, new(), token);
        Assert.Equal(ModelItemOutcome.Converted, (await writer.WriteAsync(new(plan, output), token)).Outcome);
        var graph = ModelRoot.Load(output);
        AssertPixels(Assert.Single(graph.LogicalImages).Content.Content.ToArray(), softAlpha: true);
        Assert.Single(graph.LogicalMeshes);
        Assert.Single(graph.LogicalSkins);
        AssertInput(source, art.Reference, length);
    }

    /// <summary>Registers an empty model identity for direct production resolver checks without granting filesystem access.</summary>
    private static ModelSourceItem AddModel(AseTextureStreamingSource source) =>
        new(source, source.Add("models/body.grn", [], 0, 0));

    /// <summary>Encodes independent two-pixel fixtures, with ordinary BMP opacity or PNG/TGA soft alpha.</summary>
    private static byte[] Artwork(string format)
    {
        using var image = new Image<Rgba32>(2, 1, FirstPixel);
        image[1, 0] = format == "bmp" ? FirstPixel : SecondPixel;
        using var encoded = new MemoryStream();
        switch (format)
        {
            case "bmp": image.SaveAsBmp(encoded); break;
            case "png": image.SaveAsPng(encoded); break;
            case "tga": image.SaveAsTga(encoded, new TgaEncoder { BitsPerPixel = TgaBitsPerPixel.Pixel32 }); break;
            default: throw new ArgumentOutOfRangeException(nameof(format));
        }
        return encoded.ToArray();
    }

    /// <summary>Checks exact decoded colors and intermediate alpha.</summary>
    private static void AssertPixels(byte[] encoded, bool softAlpha)
    {
        using var image = Image.Load<Rgba32>(encoded);
        Assert.Equal(2, image.Width);
        Assert.Equal(1, image.Height);
        Assert.Equal(FirstPixel, image[0, 0]);
        Assert.Equal(softAlpha ? SecondPixel : FirstPixel, image[1, 0]);
    }

    /// <summary>Verifies original identity and complete-source digest independently of the decoded or normalized output.</summary>
    private static void AssertIdentity(IEnumerable<SceneNativeState> states, AssetReference reference, byte[] prefix, long length)
    {
        var state = Assert.Single(states, state => state.Kind == "awt.granny.companion");
        Assert.Equal(reference, state.SourceLocation!.AssetReference);
        using var details = JsonDocument.Parse(state.PayloadJson);
        Assert.Equal(reference.Path, details.RootElement.GetProperty("path").GetString());
        Assert.Equal(reference.SourceId, details.RootElement.GetProperty("sourceId").GetString());
        Assert.Equal(reference.OccurrenceId, details.RootElement.GetProperty("occurrence").GetString());
        Assert.Equal(length, details.RootElement.GetProperty("length").GetInt64());
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(prefix);
        Span<byte> padding = stackalloc byte[4096];
        padding.Fill(0xA5);
        for (var remaining = length - prefix.Length; remaining > 0; remaining -= Math.Min(remaining, padding.Length))
            hash.AppendData(padding[..(int)Math.Min(remaining, padding.Length)]);
        Assert.Equal(Convert.ToHexStringLower(hash.GetHashAndReset()), details.RootElement.GetProperty("sha256").GetString());
    }

    /// <summary>Checks one captured original cursor, bounded source reads and caller-retained source lifetime.</summary>
    private static void AssertInput(AseTextureStreamingSource source, AssetReference reference, long expectedRead)
    {
        var opened = Assert.Single(source.Opened);
        Assert.Equal(reference, opened.Reference);
        Assert.Equal(expectedRead, opened.Stream.BytesRead);
        Assert.InRange(opened.Stream.MaximumReadRequest, 1, SourceReadChunk);
        Assert.True(opened.Stream.Disposed);
        Assert.False(source.Disposed);
    }
}
