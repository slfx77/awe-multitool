// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Sources;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks native ASE appearance using actual retained-source preparation and independently authored companions.</summary>
public sealed class AseModelSourceAppearanceTests
{
    private static readonly Rgba32 OwnColor = new(23, 181, 61, 255);
    private static readonly Rgba32 DonorColor = new(19, 41, 211, 255);
    private static readonly Rgba32 BitmapColor = new(203, 29, 47, 255);

    /// <summary>The original class keeps its binding even when borrowed UVs come from a differently skinned class.</summary>
    [Fact]
    public async Task OriginalClassTextureOutranksDonorClassAndAuthoredBitmap()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/bennywalk.ASE", AseSourceAppearanceFixture.Ase(false), "pose-7");
        source.Add("game/ase/carlwalk.ASE", AseSourceAppearanceFixture.Ase(true, "artist.bmp"), "surface-2");
        var own = source.Add("game/png/benny.png", AseSourceAppearanceFixture.Png(OwnColor));
        var donor = source.Add("game/png/carl.png", AseSourceAppearanceFixture.Png(DonorColor));
        var bitmap = source.Add("game/png/artist.png", AseSourceAppearanceFixture.Png(BitmapColor));

        var result = await PrepareAsync(source, original);

        AssertImage(result, "benny", OwnColor);
        Assert.Contains(source.Opened, item => item.Reference == own.Reference);
        Assert.DoesNotContain(source.Opened, item => item.Reference == donor.Reference || item.Reference == bitmap.Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>An unclaimed pose uses the borrowed surface's engine class before its material bitmap.</summary>
    [Fact]
    public async Task DonorClassTextureOutranksAuthoredBitmap()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture_walk.ASE", AseSourceAppearanceFixture.Ase(false));
        source.Add("game/ase/bennystop.ASE", AseSourceAppearanceFixture.Ase(true, "artist.bmp"));
        source.Add("game/png/benny.png", AseSourceAppearanceFixture.Png(DonorColor));
        var bitmap = source.Add("game/png/artist.png", AseSourceAppearanceFixture.Png(BitmapColor));

        var result = await PrepareAsync(source, original);

        AssertImage(result, "benny", DonorColor);
        Assert.DoesNotContain(source.Opened, item => item.Reference == bitmap.Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>A plain material's face ids keep its surface: it prepares textured and still lends its UVs to a pose.</summary>
    /// <remarks>Jimmy Neutron's bennystop.ASE numbers its faces 0 to 5 under one plain material.</remarks>
    [Fact]
    public async Task PlainMaterialFaceIdsKeepSurfaceAndDonor()
    {
        await using var source = new AseSourceAppearanceFixture();
        var surface = source.Add("game/ase/bennystop.ASE",
            AseSourceAppearanceFixture.Ase(true).Replace("*MESH_MTLID 0", "*MESH_MTLID 3", StringComparison.Ordinal));
        var pose = source.Add("game/ase/bennywalk.ASE", AseSourceAppearanceFixture.Ase(false));
        source.Add("game/png/benny.png", AseSourceAppearanceFixture.Png(OwnColor));

        var own = await PrepareAsync(source, surface);
        var posed = await PrepareAsync(source, pose);

        AssertImage(own, "benny", OwnColor);
        AssertImage(posed, "benny", OwnColor);
        Assert.DoesNotContain(posed.Diagnostics, item => item.Code is "awt.ase.invalid-preview-donor" or "awt.ase.donor-surface");
        AssertBorrowedSource(source);
    }

    /// <summary>A missing explicit class image does not silently substitute the material's unrelated artist bitmap.</summary>
    [Fact]
    public async Task MissingNamedClassTextureDoesNotFallThroughToBitmap()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/bennystop.ASE", AseSourceAppearanceFixture.Ase(true, "artist.bmp"));
        var bitmap = source.Add("game/png/artist.png", AseSourceAppearanceFixture.Png(BitmapColor));

        var result = await PrepareAsync(source, original);

        Assert.Empty(result.Images);
        Assert.Null(Assert.Single(result.Materials).Texture);
        Assert.Equal(new Vector4(.2f, .4f, .6f, 1), result.Materials[0].BaseColor);
        Assert.DoesNotContain(source.Opened, item => item.Reference == bitmap.Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>A valid APNG passes complete frame admission and retains original artwork and root-frame alpha.</summary>
    [Fact]
    public async Task AnimatedPngCompanionUsesFirstFrameMetadataAndPreservesOriginalBytes()
    {
        // This is the same two-frame ImageSharp APNG construction used by LooseImageFileTests.
        using var first = new Image<Rgba32>(2, 1, OwnColor);
        using var later = new Image<Rgba32>(2, 1, new Rgba32(0, 0, 255, 128));
        first.Frames.AddFrame(later.Frames.RootFrame);
        first.Metadata.GetPngMetadata().AnimateRootFrame = true;
        foreach (var frame in first.Frames) frame.Metadata.GetPngMetadata().BlendMethod = PngBlendMethod.Source;
        using var encoded = new MemoryStream();
        await first.SaveAsPngAsync(encoded,
            new PngEncoder { ColorType = PngColorType.RgbWithAlpha, BitDepth = PngBitDepth.Bit8 }, TestContext.Current.CancellationToken);
        var bytes = encoded.ToArray();
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        source.Add("game/png/face.png", bytes);

        var result = await PrepareAsync(source, original);

        AssertImage(result, "face", OwnColor);
        Assert.Equal(bytes, Assert.Single(result.Images).CopyContent());
        Assert.Equal(SceneAlphaMode.Opaque, Assert.Single(result.Materials).AlphaMode);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "awt.ase.companion-unreadable");
        AssertBorrowedSource(source);
    }

    /// <summary>A tiny encoded animation exceeding aggregate canvas storage is rejected before any frame pixels are decoded.</summary>
    [Fact]
    public async Task AnimatedTextureTotalExceedingBudgetIsRejectedBeforeDecode()
    {
        // Valid GIF metadata and two one-pixel LZW frames in a 4096-by-8193 logical canvas.
        // One frame plus scratch/result canvases fits 512 MiB; two frames plus those canvases do not.
        // GIF has no CRC, and these 50 bytes require no large fixture image or compressed payload.
        byte[] bytes =
        [
            71, 73, 70, 56, 57, 97, 0, 16, 1, 32, 128, 0, 0, 255, 0, 0, 0, 0, 255,
            44, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 68, 1, 0,
            44, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 76, 1, 0, 59
        ];
        using var input = new MemoryStream(bytes, writable: false);
        var census = ImageFrameDecoder.InspectFrames(input,
            new ImageFramePolicy(Array.MaxLength / 4, int.MaxValue, 4096, 512L * 1024 * 1024),
            TestContext.Current.CancellationToken);
        Assert.Equal(1, census.FrameCount);
        Assert.Equal(ImageFrameInspectionStatus.MemoryLimit, census.Status);
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        // The game's lookup admits PNG names; decoding still identifies the original bytes by content.
        source.Add("game/png/face.png", bytes);

        var failure = await Assert.ThrowsAsync<NotSupportedException>(() => PrepareAsync(source, original));

        Assert.StartsWith("ASE texture preparation requires a complete bounded frame layout:", failure.Message);
        Assert.Contains("decoded-pixel storage budget", failure.Message, StringComparison.Ordinal);
        AssertBorrowedSource(source);
    }

    /// <summary>Artist paths supply only the basename, while the admitted image remains an exact retained-source occurrence.</summary>
    /// <param name="artistPath">An absolute authoring-machine path using either supported separator.</param>
    [Theory]
    [InlineData("D:\\artist\\private\\face.bmp")]
    [InlineData("/artist/private/face.bmp")]
    public async Task ArtistAbsolutePathResolvesOnlyItsRetainedSourceBasename(string artistPath)
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("disc/DATA1/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, artistPath), "mesh-3");
        var texture = source.Add("disc/DATA1/png/face.png", AseSourceAppearanceFixture.Png(BitmapColor), "image-11");
        var otherRoot = source.Add("other/png/face.png", AseSourceAppearanceFixture.Png(OwnColor), "image-19");

        var result = await PrepareAsync(source, original);

        Assert.Equal(original.Reference.ToString(), result.SourceIdentity);
        AssertImage(result, "face", BitmapColor);
        Assert.Equal([original.Reference, texture.Reference], source.Opened.Select(item => item.Reference));
        Assert.DoesNotContain(source.Opened, item => item.Reference == otherRoot.Reference);
        AssertBorrowedSource(source);
        await source.DisposeAsync();
        AssertImage(result, "face", BitmapColor);
    }

    /// <summary>The existing loose-image recipe takes precedence before anchored containers are opened.</summary>
    [Fact]
    public async Task LooseBitmapOutranksShapeAnchoredContainer()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        source.Add("game/png/face.png", AseSourceAppearanceFixture.Png(BitmapColor));
        var container = source.Add("game/world/level.omt",
            AseSourceAppearanceFixture.Container("__fixture", "face", DonorColor));

        var result = await PrepareAsync(source, original);

        AssertImage(result, "face", BitmapColor);
        Assert.DoesNotContain(source.Opened, item => item.Reference == container.Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>A canvas with the same name cannot supply appearance unless its own container also holds the model shape.</summary>
    [Fact]
    public async Task ContainerFallbackRequiresShapeAndCanvasInSameSourceOccurrence()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        source.Add("game/world/a-unrelated.omt", AseSourceAppearanceFixture.Container("another-model", "face", OwnColor));
        var selected = source.Add("game/world/b-matching.omt",
            AseSourceAppearanceFixture.Container("__fixture", "face", DonorColor), "container-12");

        var result = await PrepareAsync(source, original);

        AssertImage(result, "face", DonorColor);
        Assert.Contains(source.Opened, item => item.Reference == selected.Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>Texture names that resolve to multiple case-insensitive source occurrences fail without choosing enumeration order.</summary>
    /// <param name="secondName">An identical or case-varied basename for the second source occurrence.</param>
    [Theory]
    [InlineData("face.png")]
    [InlineData("FACE.PNG")]
    public async Task DuplicateTextureOccurrencesFailExplicitly(string secondName)
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        source.Add("game/png/face.png", AseSourceAppearanceFixture.Png(OwnColor), "first");
        source.Add("game/png/" + secondName, AseSourceAppearanceFixture.Png(DonorColor), "second");

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => PrepareAsync(source, original));

        Assert.Contains("ambiguous", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(source.Opened, item => item.Reference.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        AssertBorrowedSource(source);
    }

    /// <summary>Ambiguous donor identities remain an explicit failure before any competing donor payload can lend a surface.</summary>
    [Fact]
    public async Task DuplicateDonorOccurrencesFailExplicitly()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture_walk.ASE", AseSourceAppearanceFixture.Ase(false));
        source.Add("game/ase/__fixture_stop.ASE", AseSourceAppearanceFixture.Ase(true), "first");
        source.Add("game/ase/__fixture_stop.ASE", AseSourceAppearanceFixture.Ase(true), "second");

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => PrepareAsync(source, original));

        Assert.Contains("ambiguous", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original.Reference, Assert.Single(source.Opened).Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>An anchored container still cannot select between duplicate native canvas names.</summary>
    [Fact]
    public async Task DuplicateAnchoredCanvasesFailExplicitly()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        source.Add("game/world/level.omt",
            AseSourceAppearanceFixture.Container("__fixture", "face", DonorColor, duplicateCanvas: true));

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => PrepareAsync(source, original));

        Assert.Contains("ambiguous", failure.Message, StringComparison.OrdinalIgnoreCase);
        AssertBorrowedSource(source);
    }

    /// <summary>The retained-source adapter borrows donor UVs and keeps the established Y-up geometry and relative animation.</summary>
    [Fact]
    public async Task DonorGeometryUvsAndAnimationMatchExistingAppearanceBuilder()
    {
        await using var source = new AseSourceAppearanceFixture();
        var originalText = AseSourceAppearanceFixture.Ase(false, animated: true);
        var donorText = AseSourceAppearanceFixture.Ase(true);
        var original = source.Add("game/ase/__fixture_walk.ASE", originalText, "original-4");
        var donor = source.Add("game/ase/__fixture_stop.ASE", donorText, "surface-7");
        var token = TestContext.Current.CancellationToken;
        var expected = AseModelAppearanceBuilder.Build(
            AseParser.ParseStrict(originalText, "__fixture_walk", original.Reference.Path, token),
            donor: AseParser.ParseStrict(donorText, "__fixture_stop", donor.Reference.Path, token), cancellationToken: token);

        var result = await PrepareAsync(source, original);

        var actualPrimitive = Assert.Single(Assert.Single(result.Meshes).Primitives);
        var expectedPrimitive = Assert.Single(Assert.Single(expected.Meshes).Primitives);
        Assert.Equal(expectedPrimitive.Vertices, actualPrimitive.Vertices);
        Assert.Equal(expectedPrimitive.Indices, actualPrimitive.Indices);
        Assert.Equal(new Vector3(0, 2, -1), actualPrimitive.Vertices[2].Position);
        Assert.Equal(new Vector2(1.25f, .6f), actualPrimitive.Vertices[1].TexCoord);
        Assert.Equal(expectedPrimitive.MorphTargets[0].PositionDeltas, actualPrimitive.MorphTargets[0].PositionDeltas);
        Assert.All(actualPrimitive.MorphTargets[0].PositionDeltas, delta => Assert.Equal(new Vector3(0, 2, 0), delta));
        var actualTrack = Assert.Single(Assert.Single(result.Animations).MorphTracks);
        var expectedTrack = Assert.Single(Assert.Single(expected.Animations).MorphTracks);
        Assert.Equal(expectedTrack.Times, actualTrack.Times);
        Assert.Equal(expectedTrack.Weights, actualTrack.Weights);
        Assert.Equal(expected.Materials[0].BaseColor, result.Materials[0].BaseColor);
        Assert.Equal(original.Reference.ToString(), result.SourceIdentity);
        SceneValidation.Validate(result, token);
        AssertBorrowedSource(source);
    }

    /// <summary>Pre-cancellation prevents catalog access or input acquisition and leaves source ownership with the caller.</summary>
    [Fact]
    public async Task PreCancellationDoesNotOpenOrDisposeSource()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            AseModelSourceAppearance.PrepareAsync(new ModelSourceItem(source, original), cancellation.Token).AsTask());

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Empty(source.Opened);
        Assert.Equal(0, source.Enumerations);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation after opening an encoded texture retires both inputs without disposing the source owner.</summary>
    [Fact]
    public async Task CancellationDuringTextureReadDisposesAcquiredStreams()
    {
        await using var source = new AseSourceAppearanceFixture();
        var original = source.Add("game/ase/__fixture.ASE", AseSourceAppearanceFixture.Ase(true, "face.bmp"));
        var texture = source.Add("game/png/face.png", AseSourceAppearanceFixture.Png(BitmapColor));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.OnRead = reference => { if (reference == texture.Reference) cancellation.Cancel(); };

        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            AseModelSourceAppearance.PrepareAsync(new ModelSourceItem(source, original), cancellation.Token).AsTask());

        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Contains(source.Opened, item => item.Reference == texture.Reference);
        AssertBorrowedSource(source);
    }

    /// <summary>Uses the actual source-bound adapter with the test lifetime cancellation token.</summary>
    private static async Task<ModelDocument> PrepareAsync(AseSourceAppearanceFixture source, AssetEntry entry) =>
        await AseModelSourceAppearance.PrepareAsync(new ModelSourceItem(source, entry), TestContext.Current.CancellationToken);

    /// <summary>Checks independently decoded prepared image pixels instead of relying on an image label alone.</summary>
    private static void AssertImage(ModelDocument scene, string name, Rgba32 expected)
    {
        var image = Assert.Single(scene.Images);
        Assert.Equal(name, image.Name);
        using var decoded = Image.Load<Rgba32>(image.CopyContent());
        for (var y = 0; y < decoded.Height; y++)
            for (var x = 0; x < decoded.Width; x++)
                Assert.Equal(expected, decoded[x, y]);
        Assert.NotNull(Assert.Single(scene.Materials).Texture);
    }

    /// <summary>Checks that all acquired cursors retired while caller-owned source lifetime remained untouched.</summary>
    private static void AssertBorrowedSource(AseSourceAppearanceFixture source)
    {
        Assert.False(source.Disposed);
        Assert.NotEmpty(source.Opened);
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposed));
    }
}
