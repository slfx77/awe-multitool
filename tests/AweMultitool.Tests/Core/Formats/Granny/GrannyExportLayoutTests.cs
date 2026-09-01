using AweMultitool.Core.Formats.Granny;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrannyExportLayoutTests
{
    [Fact]
    public void DirectorySourcesKeepTheirRootRelativeIdentityWhileSingleFilesStayFlat()
    {
        var inputRoot = Path.GetFullPath(Path.Combine("input", "models"));
        var nested = Path.Combine(inputRoot, "Models", "Items", "Outfit", "top01_model.GR2");

        Assert.Equal(
            Path.Combine("Models", "Items", "Outfit", "top01_model.GR2"),
            GrannyExportLayout.RelativeSourcePath(nested, inputRoot));
        Assert.Equal(
            "top01_model.GR2",
            GrannyExportLayout.RelativeSourcePath(nested, inputRoot: null));
    }

    [Fact]
    public void ModelDestinationsKeepParentsSoDuplicateStemsCannotOverwrite()
    {
        var outputRoot = Path.GetFullPath(Path.Combine("output", "models"));
        var outfit = GrannyExportLayout.ModelPath(
            outputRoot,
            Path.Combine("Models", "Items", "Outfit", "top01_model.GR2"));
        var pieces = GrannyExportLayout.ModelPath(
            outputRoot,
            Path.Combine("Models", "Items", "Pieces", "top01_model.GR2"));

        Assert.Equal(
            Path.Combine(outputRoot, "Models", "Items", "Outfit", "top01_model.glb"),
            outfit);
        Assert.Equal(
            Path.Combine(outputRoot, "Models", "Items", "Pieces", "top01_model.glb"),
            pieces);
        Assert.NotEqual(outfit, pieces);
    }

    [Fact]
    public void SameParentGenerationCollisionUsesOneSharedDisambiguatedIdentity()
    {
        var inputRoot = Path.GetFullPath(Path.Combine("input", "models"));
        var granny1 = Path.Combine(inputRoot, "Models", "shared.grn");
        var granny2 = Path.Combine(inputRoot, "Models", "shared.gr2");

        var plans = GrannyExportLayout.PlanSources([granny1, granny2], inputRoot);

        Assert.Equal([granny2, granny1], plans.Select(plan => plan.SourcePath));
        Assert.Equal(
            [
                Path.Combine("Models", "shared.gr2"),
                Path.Combine("Models", "shared-grn.grn"),
            ],
            plans.Select(plan => plan.RelativeSourcePath));

        var modelRoot = Path.GetFullPath(Path.Combine("output", "models"));
        var textureRoot = Path.GetFullPath(Path.Combine("output", "textures"));
        foreach (var plan in plans)
        {
            var modelPath = GrannyExportLayout.ModelPath(modelRoot, plan.RelativeSourcePath);
            var texturePath = GrannyExportLayout.TexturePath(
                textureRoot, plan.RelativeSourcePath, 1, "surface.bmp");
            Assert.Equal(
                Path.GetFileNameWithoutExtension(modelPath),
                Path.GetFileName(Path.GetDirectoryName(texturePath)));
        }
    }

    [Fact]
    public void RepeatedExtensionConflictsUseStableOrdinalsIndependentOfInputOrder()
    {
        var sources = new[] { "foo.gr2", "FOO.GR2", "Foo.Gr2" };

        var forward = GrannyExportLayout.PlanSources(sources, inputRoot: null);
        var reverse = GrannyExportLayout.PlanSources(sources.Reverse(), inputRoot: null);

        Assert.Equal(forward, reverse);
        Assert.Equal(
            ["foo.gr2", "foo-gr2.gr2", "foo-gr2-2.gr2"],
            forward.Select(plan => plan.RelativeSourcePath.ToLowerInvariant()));
    }

    [Theory]
    [InlineData("CON.gr2", "_CON.gr2")]
    [InlineData("bad?.gr2", "bad*.gr2")]
    public void PortableDestinationCollisionsReceiveDistinctPlannedIdentities(
        string first, string second)
    {
        var plans = GrannyExportLayout.PlanSources([first, second], inputRoot: null);
        var outputRoot = Path.GetFullPath(Path.Combine("output", "portable-models"));
        var destinations = plans
            .Select(plan => GrannyExportLayout.ModelPath(outputRoot, plan.RelativeSourcePath))
            .ToList();

        Assert.Equal(2, destinations.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(destinations, destination => Assert.StartsWith(outputRoot, destination));
    }

    [Theory]
    [InlineData(@"D:\!Work\Scooby Doo\Art\characters\belt.bmp", "belt")]
    [InlineData(@"\\Aweserver\public\craig\BarrelofNuts\barreloNuts.tga", "barreloNuts")]
    public void TextureDestinationsUseOnlyTheSourceLeaf(string artistPath, string expectedStem)
    {
        var outputRoot = Path.GetFullPath(Path.Combine("output", "textures"));
        var relativeModel = Path.Combine(
            "scenes", "L00_Minigames", "Javver", "models", "trashcan_model.GR2");

        var output = GrannyExportLayout.TexturePath(
            outputRoot, relativeModel, ordinal: 5, artistPath);

        Assert.Equal(
            Path.Combine(
                outputRoot,
                "scenes", "L00_Minigames", "Javver", "models", "trashcan_model",
                $"5-{expectedStem}.png"),
            output);
        Assert.DoesNotContain("Aweserver", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("!Work", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TextureDestinationsCarryOrdinalFallbackAndPortableSanitisation()
    {
        var outputRoot = Path.GetFullPath(Path.Combine("output", "textures"));
        var relativeModel = Path.Combine("models", "person.grn");

        var fallback = GrannyExportLayout.TexturePath(
            outputRoot, relativeModel, ordinal: 1, textureSourceName: null);
        var unsafeName = GrannyExportLayout.TexturePath(
            outputRoot, relativeModel, ordinal: 2, "C:\\artist\\bad<>:\"|?*.bmp");

        Assert.Equal(
            Path.Combine(outputRoot, "models", "person", "1-texture.png"),
            fallback);
        Assert.StartsWith(
            Path.Combine(outputRoot, "models", "person", "2-bad"),
            unsafeName,
            StringComparison.Ordinal);
        Assert.DoesNotContain('<', Path.GetFileName(unsafeName));
        Assert.DoesNotContain('>', Path.GetFileName(unsafeName));
        Assert.DoesNotContain(':', Path.GetFileName(unsafeName));
        Assert.DoesNotContain('"', Path.GetFileName(unsafeName));
        Assert.DoesNotContain('|', Path.GetFileName(unsafeName));
        Assert.DoesNotContain('?', Path.GetFileName(unsafeName));
        Assert.DoesNotContain('*', Path.GetFileName(unsafeName));
    }

    [Fact]
    public void AdversarialSourceIdentitiesAndInvalidOrdinalsAreRejected()
    {
        var outputRoot = Path.GetFullPath(Path.Combine("output", "models"));
        var inputRoot = Path.GetFullPath(Path.Combine("input", "models"));
        var outside = Path.GetFullPath(Path.Combine(inputRoot, "..", "outside.gr2"));

        Assert.Throws<InvalidDataException>(() =>
            GrannyExportLayout.RelativeSourcePath(outside, inputRoot));
        Assert.Throws<InvalidDataException>(() =>
            GrannyExportLayout.ModelPath(outputRoot, Path.Combine("..", "escape.gr2")));
        Assert.Throws<InvalidDataException>(() =>
            GrannyExportLayout.ModelPath(outputRoot, @"C:\artist\rooted.gr2"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            GrannyExportLayout.TexturePath(outputRoot, "model.gr2", 0, "texture.bmp"));
    }
}
