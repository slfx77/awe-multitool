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
    /// A separate clip's <c>0x1204</c> tracks decode one per bone, and a self-contained file — its mesh
    /// and its own tracks together — recovers the file's bone/track permutation when asked, and stays
    /// at bind when not (the default the level assembler relies on).
    /// </summary>
    [CorpusFact]
    public void ASelfContainedModelPlaysItsOwnAnimation()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs Negatron is not staged.");

        var walkPath = negatron!.File("grn/jimmywalk.grn");
        var scratchPath = negatron.File("grn/jimmyscratch.grn");
        Assert.NotNull(walkPath);
        Assert.NotNull(scratchPath);

        // A separate clip decodes: one track per bone, times in seconds.
        var walk = GrannyFile.Parse(File.ReadAllBytes(walkPath!), "jimmywalk.grn");
        var clip = GrnAnimation.Decode(walk, "jimmywalk");
        Assert.NotNull(clip);
        Assert.Equal(37, clip!.Tracks.Count);
        Assert.InRange(clip.Duration, 0.8f, 0.85f);

        // jimmyscratch keeps its mesh and its tracks in one file — one track per bone — so it can
        // recover their bind-transform correspondence without cross-file retargeting.
        var grn = GrannyFile.Parse(File.ReadAllBytes(scratchPath!), "jimmyscratch.grn");
        var document = GrnModelBuilder.Build(grn, "jimmyscratch", animate: true);
        Assert.NotNull(document);
        Assert.Single(document!.SkeletalAnimations);
        Assert.NotEmpty(document.SkeletalAnimations[0].Tracks);

        var (glb, _) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        var joints = document.Skins[0].JointNodeIndices.Length;
        SkinnedGlbAssert.IsSkinned(glb!, "jimmyscratch", minNodes: joints + 1, expectedJoints: joints, expectAnimation: true);

        // Its old rotation-only skin interpretation opened one seam to 3.71x. The 0c0a palette maps
        // 0702 slots to the real bones and keeps this motion within the game-1 mesh oracle's range.
        var stretch = SkinnedAnimationAssert.Measure(document);
        Assert.InRange(stretch.Maximum, 0.99f, 1.5f);

        // Built without animation — the default — the same file stays at its bind pose.
        var still = GrnModelBuilder.Build(grn, "jimmyscratch");
        Assert.NotNull(still);
        Assert.Empty(still!.SkeletalAnimations);
    }

    /// <summary>
    /// All physical Granny files that carry mesh, skeleton and one track per bone animate and export.
    /// A low-poly rigid parent/child seam can intentionally open at a joint, so the gate uses each
    /// frame's 99th percentile as the broad-tear detector while retaining a generous cap on the
    /// handful of hard seams.
    /// </summary>
    [CorpusFact]
    public void EverySelfContainedAnimationExportsWithoutWidespreadTearing()
    {
        Assert.SkipUnless(paths.GrannyGames.Count == 2, "The Granny games are not staged.");

        var animated = 0;
        foreach (var build in paths.GrannyGames)
        {
            foreach (var file in build.Grn1Files)
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                var document = GrnModelBuilder.Build(grn, Path.GetFileNameWithoutExtension(file), animate: true);
                if (document?.SkeletalAnimations.Count != 1)
                {
                    continue;
                }

                animated++;
                var stretch = SkinnedAnimationAssert.Measure(document);
                Assert.True(stretch.WorstFrameP99 < 3f,
                    $"{Path.GetFileName(file)} tears broadly in one frame: " +
                    $"p99={stretch.WorstFrameP99:F3}x, max={stretch.Maximum:F3}x, " +
                    $"{stretch.WorstFrameOverThree}/{stretch.Edges} edges >3x.");
                Assert.True(stretch.Maximum < 12f,
                    $"{Path.GetFileName(file)} has an implausible spike: max={stretch.Maximum:F3}x.");

                var (glb, _) = GltfModelExporter.BuildGlbBytes(document);
                Assert.NotNull(glb);
            }
        }

        Assert.Equal(15, animated);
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
