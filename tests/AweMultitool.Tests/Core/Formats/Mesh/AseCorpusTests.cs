using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>
///     Acceptance gates for the 3ds Max ASCII character meshes.
/// </summary>
public sealed class AseCorpusTests(TestPaths paths)
{
    private const int ExpectedFiles = 254;
    private const int ExpectedAnimatedFiles = 171;

    /// <summary>
    ///     Drawn triangles. Excludes the 482 belonging to the Max Biped rigs that two files export as
    ///     solid geometry alongside their character.
    /// </summary>
    private const int ExpectedTriangles = 73_447;

    [CorpusFact]
    public void EveryCharacterMeshParsesWithConsistentAnimationTopology()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var files = 0;
        var animated = 0;

        foreach (var file in paths.AseFiles)
        {
            var scene = AseParser.ParseFile(file);
            Assert.NotEmpty(scene.Objects);

            // Max counts in ticks at a fixed rate. Every scene's declared frame rate and tick count
            // multiply out to it, which is what lets keyframe times be read without inference.
            Assert.Equal(AseParser.TicksPerSecond, scene.FrameSpeed * scene.TicksPerFrame);

            var fileIsAnimated = false;
            foreach (var obj in scene.Objects)
            {
                // Two files export Max's Biped rig, whose helper nodes carry no mesh at all.
                if (obj.Frames.Count == 0)
                {
                    continue;
                }

                var rest = obj.Frames[0];

                foreach (var frame in obj.Frames)
                {
                    // Morph targets need a shared topology: every pose must agree on counts.
                    Assert.Equal(rest.Vertices.Length, frame.Vertices.Length);
                    Assert.Equal(rest.Faces.Length, frame.Faces.Length);

                    foreach (var face in frame.Faces)
                    {
                        Assert.InRange(face.A, 0, frame.Vertices.Length - 1);
                        Assert.InRange(face.B, 0, frame.Vertices.Length - 1);
                        Assert.InRange(face.C, 0, frame.Vertices.Length - 1);
                    }

                    // A textured mesh indexes its coordinates per face, in their own index space.
                    foreach (var texFace in frame.TexFaces)
                    {
                        Assert.InRange(texFace.A, 0, frame.TexCoords.Length - 1);
                        Assert.InRange(texFace.B, 0, frame.TexCoords.Length - 1);
                        Assert.InRange(texFace.C, 0, frame.TexCoords.Length - 1);
                    }
                }

                fileIsAnimated |= obj.IsAnimated;
            }

            if (fileIsAnimated)
            {
                animated++;
            }

            files++;
        }

        Assert.Equal(ExpectedFiles, files);
        Assert.Equal(ExpectedAnimatedFiles, animated);
    }

    [CorpusFact]
    public void EveryCharacterMeshExportsToAValidGlb()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var textures = new GameTextureLibrary(paths.InstalledDir!);
        var exported = 0;
        var triangles = 0;
        var withAnimation = 0;

        foreach (var file in paths.AseFiles)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var scene = AseParser.ParseFile(file);
            var document = AseSceneBuilder.Build(scene, textures);
            var (glb, count) = GltfModelExporter.BuildGlbBytes(document);

            Assert.NotNull(glb);
            GlbAssert.IsValid(glb!, name);

            // The exporter must not silently drop geometry the parser found.
            Assert.Equal(document.TriangleCount, count);

            if (document.Animation is not null)
            {
                withAnimation++;
            }

            triangles += count;
            exported++;
        }

        Assert.Equal(ExpectedFiles, exported);
        Assert.Equal(ExpectedAnimatedFiles, withAnimation);
        Assert.Equal(ExpectedTriangles, triangles);

        // What remains unresolved is only ever an orphan's *BITMAP stem: a mesh no engine class
        // claims, falling back to the dead path in its own material. Every mesh the class table
        // covers resolves, which is what makes this list short and boring. A name reappearing here
        // that the table used to cover would mean the table stopped being consulted.
        // ("jimmylast" and "target2" left the list when pointarrow.ASE and switch.ASE gained their
        // class textures — 3darrow.png and switch.png — instead of falling back to the dead stems
        // in their own materials.)
        Assert.Equal(
            [
                "cageopen", "cement", "door01", "doorcave", "enter", "fireplacedoors", "grass",
                "jdoor", "pipes", "press", "props", "waste1", "water"
            ],
            textures.Missing.Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>
    ///     Max is right-handed Z-up and glTF right-handed Y-up, so the conversion must lift the model
    ///     upright rather than leaving it on its face.
    /// </summary>
    [CorpusFact]
    public void MaxCoordinatesConvertToAnUprightYUpModel()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var file = Path.Combine(paths.AseDir!, "bennystop.ASE");
        Assert.SkipUnless(File.Exists(file), "bennystop.ASE not present.");

        var scene = AseParser.Parse(File.ReadAllText(file), "bennystop");
        var source = scene.Objects[0].Frames[0].Vertices;

        var maxLow = new Vector3(source.Min(v => v.X), source.Min(v => v.Y), source.Min(v => v.Z));
        var maxHigh = new Vector3(source.Max(v => v.X), source.Max(v => v.Y), source.Max(v => v.Z));

        var document = AseSceneBuilder.Build(scene);
        var positions = document.Meshes
            .SelectMany(m => m.Primitives)
            .SelectMany(p => p.Vertices)
            .Select(v => v.Position)
            .ToArray();

        // (x, y, z) -> (x, z, -y): Max's up axis becomes glTF's, and depth is negated.
        Assert.Equal(maxLow.X, positions.Min(p => p.X), 3);
        Assert.Equal(maxLow.Z, positions.Min(p => p.Y), 3);
        Assert.Equal(-maxHigh.Y, positions.Min(p => p.Z), 3);
        Assert.Equal(maxHigh.Z, positions.Max(p => p.Y), 3);

        // The tallest axis is the vertical one, which a wrong axis assignment would break.
        var size = new Vector3(
            positions.Max(p => p.X) - positions.Min(p => p.X),
            positions.Max(p => p.Y) - positions.Min(p => p.Y),
            positions.Max(p => p.Z) - positions.Min(p => p.Z));
        Assert.True(size.Y > size.X && size.Y > size.Z, $"Model is not upright: {size}.");
    }

    /// <summary>
    ///     The animation files carry no surface of their own and borrow one from the character's base
    ///     mesh, which is the only file of the set that ships texture coordinates and a material.
    /// </summary>
    [CorpusFact]
    public void AnimationFilesBorrowTheirSurfaceFromTheCharacterBaseMesh()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var companions = new AseCompanionIndex(paths.AseDir!);
        var textures = new GameTextureLibrary(paths.InstalledDir!);

        var withoutSurface = 0;
        var borrowed = 0;
        var stillUntextured = new List<string>();

        foreach (var file in paths.AseFiles)
        {
            var scene = AseParser.ParseFile(file);
            var hasOwnSurface = scene.Objects.Any(static o => o.Frames.Count > 0 && o.Frames[0].TexCoords.Length > 0);
            if (hasOwnSurface)
            {
                continue;
            }

            withoutSurface++;
            var donor = companions.FindDonor(scene, file);
            if (donor is null)
            {
                stillUntextured.Add(scene.Name);
                continue;
            }

            borrowed++;

            // Borrowing has to produce real coordinates, not a zeroed channel.
            var document = AseSceneBuilder.Build(scene, textures, donor);
            var mapped = document.Meshes
                .SelectMany(m => m.Primitives)
                .SelectMany(p => p.Vertices)
                .Any(v => v.TexCoord != Vector2.Zero);
            Assert.True(mapped, $"{scene.Name}: borrowed a surface but produced no texture coordinates.");
        }

        Assert.Equal(116, withoutSurface);
        Assert.Equal(108, borrowed);

        // The eight left over have no sibling of matching topology anywhere in the corpus.
        Assert.Equal(8, stillUntextured.Count);
    }

    /// <summary>
    ///     Files group into characters: one textured base plus the poses that borrow its surface.
    /// </summary>
    [CorpusFact]
    public void FilesGroupIntoCharactersRatherThanOneEntryPerPose()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var characters = new AseCompanionIndex(paths.AseDir!).GroupCharacters();

        // Every file lands in exactly one group, and nothing is listed twice.
        var files = characters
            .SelectMany(c => c.AnimationPaths.Append(c.BasePath))
            .ToList();
        Assert.Equal(ExpectedFiles, files.Count);
        Assert.Equal(files.Count, files.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var benny = characters.Single(c => c.Name.Equals("benny", StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith("bennystop.ASE", benny.BasePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            ["bennyphone", "bennytalk", "bennywalk", "bennywipe", "bennywipephone"],
            benny.AnimationPaths.Select(Path.GetFileNameWithoutExtension).Order(StringComparer.OrdinalIgnoreCase));

        // The doors are all eight-vertex boxes with identical topology, but each carries its own
        // surface, so they must stay twelve props rather than collapsing into one.
        var doors = characters.Where(c =>
            c.Name.Contains("door", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Equals("gate1", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(doors.Count > 5, $"Doors collapsed into {doors.Count} entries.");
        Assert.All(doors, door => Assert.Empty(door.AnimationPaths));
    }

    /// <summary>
    ///     Files the class table never names still reach their character when an exact topology match
    ///     backs up the shared filename.
    /// </summary>
    /// <remarks>
    ///     Both directions matter. The disc holds 79 meshes the executable does not load, and the two
    ///     checked here are the ones the collapsed group name cannot reach on its own: Hugh's named
    ///     files share <c>abductst</c>, and Girl Eating Plant's rest pose carries a surface, which the
    ///     name rule refuses. The water planes are the counter-example — <c>waterlevel4</c> shares five
    ///     characters with <c>waterhydrant</c> and is a box like every other box, so topology alone
    ///     would hand the hydrant a level's worth of water.
    /// </remarks>
    [CorpusFact]
    public void UnnamedMeshesJoinTheirCharacterOnlyWhenTopologyAgrees()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var characters = new AseCompanionIndex(paths.AseDir!).GroupCharacters();

        static IEnumerable<string> Members(AseCompanionIndex.AseCharacter character)
        {
            return character.AnimationPaths
                .Append(character.BasePath)
                .Select(Path.GetFileNameWithoutExtension)
                .Select(name => name!);
        }

        var hugh = characters.Single(c => c.ClassName == "C3DAbductee");
        Assert.Contains("abductwave", Members(hugh));

        // The one textured pose becomes the base, so the other three have a surface to borrow.
        var plant = characters.Single(c => c.ClassName == "C3DGirlEatingPlant");
        Assert.EndsWith("plantstop.ASE", plant.BasePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, plant.AnimationPaths.Count);

        var hydrant = characters.Single(c => c.ClassName == "C3DHydrant");
        Assert.DoesNotContain(Members(hydrant),
            name => name.StartsWith("waterlevel", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Animated objects carry their poses as morph targets, timed from the scene's tick values.
    /// </summary>
    [CorpusFact]
    public void AnimatedMeshesCarryMorphTargetsAndAscendingKeyframes()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var checkedFiles = 0;

        foreach (var file in paths.AseFiles)
        {
            var scene = AseParser.ParseFile(file);
            if (!scene.Objects.Any(static o => o.IsAnimated))
            {
                continue;
            }

            var document = AseSceneBuilder.Build(scene);
            Assert.NotNull(document.Animation);

            var times = document.Animation!.FrameTimes;
            Assert.True(times.Count > 1, $"{scene.Name}: animation with a single keyframe.");
            for (var i = 1; i < times.Count; i++)
            {
                Assert.True(times[i] >= times[i - 1], $"{scene.Name}: keyframe times run backwards.");
            }

            // One target per pose after the rest pose, running parallel to the base vertices.
            foreach (var primitive in document.Meshes.SelectMany(m => m.Primitives))
            {
                if (primitive.MorphTargets.Count == 0)
                {
                    continue;
                }

                Assert.Equal(times.Count - 1, primitive.MorphTargets.Count);
                foreach (var target in primitive.MorphTargets)
                {
                    Assert.Equal(primitive.Vertices.Length, target.Length);
                }
            }

            checkedFiles++;
        }

        Assert.Equal(ExpectedAnimatedFiles, checkedFiles);
    }
}