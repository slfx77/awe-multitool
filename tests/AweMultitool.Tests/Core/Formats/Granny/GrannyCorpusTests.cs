using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Acceptance gates for the Granny 1 reader and its skinned export.</summary>
public sealed class GrannyCorpusTests(TestPaths paths)
{
    private const int ExpectedGrannyFiles = 1_063;

    /// <summary>
    /// The two hero characters build a skinned document whose geometry matches the decode — the real
    /// triangle count is the <c>0e06</c> count — and export to a valid skinned glTF.
    /// </summary>
    [CorpusFact]
    public void TheHeroCharactersExportToValidSkinnedGlb()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(negatron is null || employee is null, "The Granny games are not staged.");

        Check(negatron!.File("grn/jimmybase.grn"), triangles: 698, joints: 35);
        Check(employee!.File("models/people/SB_Model.grn"), triangles: 1264, joints: 48);

        static void Check(string? path, int triangles, int joints)
        {
            Assert.NotNull(path);
            var grn = GrannyFile.Parse(File.ReadAllBytes(path!), Path.GetFileName(path!));
            var document = GrnModelBuilder.Build(grn, Path.GetFileNameWithoutExtension(path!));

            Assert.NotNull(document);
            Assert.Single(document!.Skins);
            Assert.Equal(joints, document.Skins[0].JointNodeIndices.Length);

            var built = document.Meshes.Sum(mesh => mesh.Primitives.Sum(p => p.Indices.Length / 3));
            Assert.Equal(triangles, built);

            var (glb, _) = GltfModelExporter.BuildGlbBytes(document);
            Assert.NotNull(glb);
            SkinnedGlbAssert.IsSkinned(glb!, Path.GetFileName(path!), minNodes: joints + 1, expectedJoints: joints, expectAnimation: false);
        }
    }

    /// <summary>
    /// Models resolve the texture they name to the art the game ships beside them: Employee of the
    /// Month from a sibling <c>.omt</c>, Jimmy vs Negatron from a loose image.
    /// </summary>
    [CorpusFact]
    public void ModelsResolveTheirShippedTexture()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(negatron is null || employee is null, "The Granny games are not staged.");

        Textured(employee!.File("models/people/SB_Model.grn"), employee.InstalledDir);   // sibling .omt
        Textured(negatron!.File("grn/goddbase.grn"), negatron.InstalledDir);             // loose png/goddard02.png

        static void Textured(string? path, string installRoot)
        {
            Assert.NotNull(path);
            var library = new GrannyTextureLibrary(installRoot);
            var grn = GrannyFile.Parse(File.ReadAllBytes(path!), Path.GetFileName(path!));
            var document = GrnModelBuilder.Build(
                grn, Path.GetFileNameWithoutExtension(path!), name => library.Resolve(path!, name));

            Assert.NotNull(document);
            Assert.Single(document!.Textures);
            Assert.NotEmpty(document.Textures[0].PngBytes);
            Assert.Equal(0, document.Materials[0].TextureIndex);
        }
    }

    /// <summary>
    /// A clip's <c>0x1204</c> tracks decode one per bone; a model retargets a sibling clip that fits and
    /// exports it, and drops one whose retarget would tear the mesh rather than shipping a torn one.
    /// </summary>
    [CorpusFact]
    public void AModelPlaysASiblingAnimation()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs Negatron is not staged.");

        var walkPath = negatron!.File("grn/jimmywalk.grn");
        var dancePath = negatron.File("grn/jimmydance.grn");
        var basePath = negatron.File("grn/jimmybase.grn");
        Assert.NotNull(walkPath);
        Assert.NotNull(dancePath);
        Assert.NotNull(basePath);

        // The clip decodes: one track per bone, times in seconds.
        var walk = GrannyFile.Parse(File.ReadAllBytes(walkPath!), "jimmywalk.grn");
        var clip = GrnAnimation.Decode(walk, "jimmywalk");
        Assert.NotNull(clip);
        Assert.Equal(37, clip!.Tracks.Count);
        Assert.InRange(clip.Duration, 0.8f, 0.85f);

        // Bones are matched to the clip's differently-exported skeleton by their pose-invariant bind
        // fingerprint (offset and orientation), and only joints that match cleanly are driven. jimmydance
        // shares enough of the upper body to retarget without tearing, so it exports with rotation tracks.
        var model = GrannyFile.Parse(File.ReadAllBytes(basePath!), "jimmybase.grn");
        var dance = GrannyFile.Parse(File.ReadAllBytes(dancePath!), "jimmydance.grn");
        var document = GrnModelBuilder.Build(model, "jimmybase", animations: [("jimmydance", dance)]);
        Assert.NotNull(document);
        Assert.NotEmpty(document!.SkeletalAnimations);
        Assert.InRange(document.SkeletalAnimations[0].Tracks.Count, 12, 30);

        var (glb, _) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        SkinnedGlbAssert.IsSkinned(glb!, "jimmybase", minNodes: 36, expectedJoints: 35, expectAnimation: true);

        // jimmywalk's legs do not correspond cleanly, so its retarget would tear the mesh — the tear
        // guard drops it, leaving the model in its bind pose rather than shipping flung, spiked limbs.
        var walking = GrnModelBuilder.Build(model, "jimmybase", animations: [("jimmywalk", walk)]);
        Assert.NotNull(walking);
        Assert.Empty(walking!.SkeletalAnimations);
    }

    /// <summary>
    /// Every one of the 1,063 Granny files parses — the container tree closes — and the model files
    /// among them build a skinned mesh.
    /// </summary>
    [CorpusFact]
    public void EveryGrannyFileParsesAndTheModelsBuildAMesh()
    {
        Assert.SkipUnless(paths.GrannyGames.Count == 2, "The Granny games are not staged.");

        var parsed = 0;
        var models = 0;

        foreach (var build in paths.GrannyGames)
        {
            foreach (var file in build.Grn1Files)
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                parsed++;

                if (GrnModelBuilder.Build(grn, Path.GetFileNameWithoutExtension(file)) is { } document)
                {
                    models++;
                    Assert.NotEmpty(document.Meshes);
                    Assert.Single(document.Skins);
                }
            }
        }

        Assert.Equal(ExpectedGrannyFiles, parsed);
        Assert.True(models >= 200, $"only {models} of {parsed} Granny files built a mesh.");
    }
}
