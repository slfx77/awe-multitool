using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrannyTextureLibraryTests(TestPaths paths)
{
    [Theory]
    [InlineData(@"D:\Art\Characters\SpongeBob.tga", "SpongeBob")]
    [InlineData("/opt/art/Characters/SpongeBob.tga", "SpongeBob")]
    [InlineData(@"mixed/path\SpongeBob.tga", "SpongeBob")]
    [InlineData("SpongeBob.tga", "SpongeBob")]
    public void ArtistTextureStemAcceptsEitherPathSeparator(string path, string expected)
    {
        Assert.Equal(expected, GrannyTextureLibrary.SourceStem(path));
    }

    [Fact]
    public void OrdinaryLooseArtWithTheSameStemRemainsEligible()
    {
        var root = Path.Combine(
            Path.GetTempPath(), $"awe-granny-texture-{Guid.NewGuid():N}");
        var artDirectory = Path.Combine(root, "Art");
        Directory.CreateDirectory(artDirectory);
        try
        {
            var loosePath = Path.Combine(artDirectory, "biologist.sba");
            File.WriteAllBytes(
                loosePath,
                ImageWriter.WritePngToMemory(1, 1, [0x11, 0x22, 0x33, 0xFF]));
            var library = new GrannyTextureLibrary(root);

            var resolved = library.Resolve(
                Path.Combine(root, "Models", "biologist_model.GR2"),
                @"C:\Art\Characters\biologist.bmp",
                false, TestContext.Current.CancellationToken);

            Assert.NotNull(resolved);
            Assert.Equal("biologist", resolved.Name);
            Assert.Equal(1, resolved.Width);
            Assert.Equal(1, resolved.Height);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ActorCutoutBeforeValidLooseArtDoesNotSuppressTheMaterialTexture()
    {
        var root = Path.Combine(
            Path.GetTempPath(), $"awe-granny-texture-{Guid.NewGuid():N}");
        var cutoutDirectory = Path.Combine(root, "Elements", "Interface", "Actors", "Cutouts");
        var artDirectory = Path.Combine(root, "Art", "Textures");
        Directory.CreateDirectory(cutoutDirectory);
        Directory.CreateDirectory(artDirectory);
        try
        {
            var cutoutPath = Path.Combine(cutoutDirectory, "biologist.sba");
            var artPath = Path.Combine(artDirectory, "biologist.sba");
            File.WriteAllBytes(
                cutoutPath,
                ImageWriter.WritePngToMemory(1, 1, [0xAA, 0xBB, 0xCC, 0x80]));
            File.WriteAllBytes(
                artPath,
                ImageWriter.WritePngToMemory(
                    2, 1, [0x11, 0x22, 0x33, 0xFF, 0x44, 0x55, 0x66, 0xFF]));

            var candidates = LooseImageIndex.CandidatesByStem(
                root, TestContext.Current.CancellationToken)["biologist"];
            Assert.Equal([cutoutPath, artPath], candidates);

            var library = new GrannyTextureLibrary(root);
            var resolved = library.Resolve(
                Path.Combine(root, "Models", "biologist_model.GR2"),
                @"C:\Art\Characters\biologist.bmp",
                false, TestContext.Current.CancellationToken);

            Assert.NotNull(resolved);
            Assert.Equal((2, 1), (resolved.Width, resolved.Height));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CorruptLooseImageBeforeValidCandidateDoesNotSuppressTheMaterialTexture()
    {
        var root = Path.Combine(
            Path.GetTempPath(), $"awe-granny-texture-{Guid.NewGuid():N}");
        var pngDirectory = Path.Combine(root, "png");
        var artDirectory = Path.Combine(root, "Art");
        Directory.CreateDirectory(pngDirectory);
        Directory.CreateDirectory(artDirectory);
        try
        {
            var corruptPath = Path.Combine(pngDirectory, "spongebob.png");
            var artPath = Path.Combine(artDirectory, "spongebob.tga");
            File.WriteAllBytes(corruptPath, "not an image"u8.ToArray());
            File.WriteAllBytes(
                artPath,
                ImageWriter.WritePngToMemory(
                    2, 1, [0x11, 0x22, 0x33, 0xFF, 0x44, 0x55, 0x66, 0xFF]));

            var candidates = LooseImageIndex.CandidatesByStem(
                root, TestContext.Current.CancellationToken)["spongebob"];
            Assert.Equal([corruptPath, artPath], candidates);

            var library = new GrannyTextureLibrary(root);
            var resolved = library.Resolve(
                Path.Combine(root, "Models", "spongebob_model.GR2"),
                @"C:\Art\Characters\spongebob.bmp",
                false, TestContext.Current.CancellationToken);

            Assert.NotNull(resolved);
            Assert.Equal((2, 1), (resolved.Width, resolved.Height));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [CorpusFact]
    public void InterfaceActorCutoutDoesNotReplaceTheBiologistMaterialTexture()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipUnless(build is not null, "Lights Camera Pants is not staged.");
        var modelPath = build.File("Models/biologist/biologist_model.GR2");
        var cutoutPath = build.File("Elements/Interface/Actors/Cutouts/biologist.sba");
        Assert.SkipUnless(modelPath is not null && cutoutPath is not null,
            "The Biologist model and interface cutout are not staged.");

        var cutout = LooseImageFile.Identify(cutoutPath);
        Assert.NotNull(cutout);
        Assert.Equal((96, 105), (cutout.Width, cutout.Height));

        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(
            File.ReadAllBytes(modelPath), Path.GetFileName(modelPath)));
        var source = Assert.IsType<Gr2Object>(Assert.Single(
            tree.RootObject["Textures"].ReadObjects()));
        Assert.Equal(256, source["Width"].ReadInt32());
        Assert.Equal(256, source["Height"].ReadInt32());
        Assert.Equal(3, source["Encoding"].ReadInt32());

        var library = new GrannyTextureLibrary(build.InstalledDir);
        Assert.Null(library.Resolve(
            modelPath,
            @"C:\Company\Sponge Bob 5 Art\3d Characters\Biologist\biologist.bmp",
            false, TestContext.Current.CancellationToken));

        var document = GrannyModelLoader.Load(modelPath, library,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(document);
        var decoded = Assert.Single(document.Textures);
        Assert.Equal((256, 256), (decoded.Width, decoded.Height));
        var embedded = Assert.IsType<ModelTexture>(Gr2TextureDecoder.Decode(source, "biologist",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(embedded.PngBytes, decoded.PngBytes);
        var material = Assert.Single(document.Materials);
        Assert.Equal(0, material.TextureIndex);
        Assert.Equal(ModelAlphaMode.Opaque, material.AlphaMode);
        Assert.Empty(document.Diagnostics);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Empty(scene.Diagnostics);
        Assert.Single(scene.Images);

        var resolved = Gr2ModelBuilder.Build(tree, "resolved", resolveTexture: _ => new ModelTexture
        {
            Name = "explicit-material-companion",
            Width = 1,
            Height = 1,
            PngBytes = ImageWriter.WritePngToMemory(1, 1, [255, 0, 0, 255])
        });
        Assert.NotNull(resolved);
        Assert.Single(resolved.Textures);
        Assert.Empty(resolved.Diagnostics);
    }
}
