using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Acceptance gates for the Granny 1 reader and its skinned export.</summary>
public sealed class GrannyCorpusTests(TestPaths paths)
{
    private const int ExpectedGrannyFiles = 1_063;

    /// <summary>
    ///     The two hero characters build a skinned document whose geometry matches the decode — the real
    ///     triangle count is the <c>0e06</c> count — and export to a valid skinned glTF.
    /// </summary>
    [CorpusFact]
    public void TheHeroCharactersExportToValidSkinnedGlb()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(negatron is null || employee is null, "The Granny games are not staged.");

        Check(negatron!.File("grn/jimmybase.grn"), 698, 35);
        Check(employee!.File("models/people/SB_Model.grn"), 1264, 48);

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
            SkinnedGlbAssert.IsSkinned(glb!, Path.GetFileName(path!), joints + 1, joints, false);
        }
    }

    /// <summary>
    ///     A model with authored bind shear exports. Granny stores a symmetric scale-shear the engine applies
    ///     as a raw matrix, but glTF node transforms may not carry shear; the reader keeps the per-axis scale
    ///     and drops the shear so the mesh still exports rather than being rejected. <c>SBWet_Model</c> is the
    ///     only shear-bearing model in the corpus.
    /// </summary>
    [CorpusFact]
    public void AModelWithBindShearStillExports()
    {
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(employee is null, "Employee of the Month is not staged.");

        var path = employee!.File("models/people/SBWet_Model.grn");
        Assert.NotNull(path);
        var grn = GrannyFile.Parse(File.ReadAllBytes(path!), "SBWet_Model.grn");
        var document = GrnModelBuilder.Build(grn, "SBWet_Model");
        Assert.NotNull(document);

        var (glb, _) = GltfModelExporter.BuildGlbBytes(document!);
        Assert.NotNull(glb);
        SkinnedGlbAssert.IsSkinned(glb!, "SBWet_Model", 49, 48, false);
    }

    /// <summary>
    ///     Models resolve the texture they name to the art the game ships beside them: Employee of the
    ///     Month from a sibling <c>.omt</c>, Jimmy vs Negatron from a loose image.
    /// </summary>
    [CorpusFact]
    public void ModelsResolveTheirShippedTexture()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(negatron is null || employee is null, "The Granny games are not staged.");

        Textured(employee!.File("models/people/SB_Model.grn"), employee.InstalledDir); // sibling .omt
        Textured(negatron!.File("grn/goddbase.grn"), negatron.InstalledDir); // loose png/goddard02.png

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
    ///     Multi-mesh bindings follow <c>0c03</c>'s geometry permutation, and every material takes its
    ///     own <c>0301</c> slot's internal art — the resolver is never consulted for a slot whose
    ///     payload decodes, because <c>__FileName</c> metadata can be recorded crosswise (san_model
    ///     names its dome and body art swapped). Patalteat also carries the only two non-Bink internal
    ///     images, one alongside each Bink representation.
    /// </summary>
    [CorpusFact]
    public void MultiMeshMaterialsResolveTheirOwnGeometryAndTexture()
    {
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(employee is null, "Employee of the Month is not staged.");

        var library = new GrannyTextureLibrary(employee!.InstalledDir);
        CheckIkp6(employee.File("models/items/ikp6_model.grn"), library);
        CheckPatalteat(employee.File("models/people/patalteat_model.grn"), library);

        static void CheckIkp6(string? path, GrannyTextureLibrary library)
        {
            Assert.NotNull(path);
            var requested = new List<string>();
            var grn = GrannyFile.Parse(File.ReadAllBytes(path!), Path.GetFileName(path!));
            var document = GrnModelBuilder.Build(grn, "ikp6", name =>
            {
                requested.Add(Path.GetFileName(name));
                return library.Resolve(path!, name, false);
            });

            Assert.NotNull(document);
            Assert.Equal([440, 100, 144], document!.Meshes.Select(Triangles));
            Assert.Equal([0, 1, 2], document.Meshes.Select(MaterialIndex));
            Assert.Empty(requested); // every slot decoded its own internal art; names come from metadata
            Assert.Equal(["condoms", "patty", "plate"], document.Textures.Select(texture => texture.Name));
            Assert.Equal([0, 1, 2], document.Materials.Select(material => material.TextureIndex));
            Assert.Equal(684, document.TriangleCount);

            var (glb, _) = GltfModelExporter.BuildGlbBytes(document);
            Assert.NotNull(glb);
            var joints = document.Skins[0].JointNodeIndices.Length;
            SkinnedGlbAssert.IsSkinned(
                glb!, "ikp6", joints + document.Meshes.Count, joints,
                false);
        }

        static void CheckPatalteat(string? path, GrannyTextureLibrary library)
        {
            Assert.NotNull(path);
            var requested = new List<string>();
            var grn = GrannyFile.Parse(File.ReadAllBytes(path!), Path.GetFileName(path!));
            var document = GrnModelBuilder.Build(grn, "patalteat", name =>
            {
                requested.Add(Path.GetFileName(name));
                return library.Resolve(path!, name, false);
            });

            Assert.NotNull(document);
            Assert.Equal([934, 80], document!.Meshes.Select(Triangles));
            Assert.Equal([0, 1], document.Meshes.Select(MaterialIndex));
            Assert.Empty(requested); // both slots decoded their own internal art
            Assert.Equal(["patrickalt", "hoeggy"], document.Textures.Select(texture => texture.Name));
            Assert.Null(library.Resolve(path!, "not-a-patalteat-material.bmp", false));

            // With no external resolver, each logical texture chooses its uncompressed RGBA image;
            // the paired Bink representations remain untouched and do not become extra textures.
            var internalOnly = GrnModelBuilder.Build(grn, "patalteat");
            Assert.NotNull(internalOnly);
            Assert.Equal(2, internalOnly!.Textures.Count);
            Assert.Equal(["patrickalt", "hoeggy"], internalOnly.Textures.Select(texture => texture.Name));
            Assert.All(internalOnly.Textures, texture =>
            {
                Assert.Equal(256, texture.Width);
                Assert.Equal(256, texture.Height);
                Assert.True(texture.HasTransparency);
                Assert.NotEmpty(texture.PngBytes);
            });
        }

        static int Triangles(ModelMesh mesh)
        {
            return mesh.Primitives.Single().TriangleCount;
        }

        static int MaterialIndex(ModelMesh mesh)
        {
            return mesh.Primitives.Single().MaterialIndex;
        }
    }

    /// <summary>Every physical multi-mesh file survives the complete document-to-GLB path.</summary>
    [CorpusFact]
    public void EveryMultiMeshModelExportsToGlb()
    {
        Assert.SkipUnless(paths.GrannyGames.Count == 2, "The Granny games are not staged.");

        var multiMeshModels = 0;
        foreach (var build in paths.GrannyGames)
        {
            var library = new GrannyTextureLibrary(build.InstalledDir);
            foreach (var file in build.Grn1Files)
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                var document = GrnModelBuilder.Build(
                    grn, Path.GetFileNameWithoutExtension(file), name => library.Resolve(file, name));
                if (document is null || document.Meshes.Count < 2)
                {
                    continue;
                }

                multiMeshModels++;
                var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
                Assert.NotNull(glb);
                Assert.Equal(document.TriangleCount, triangles);
            }
        }

        Assert.Equal(33, multiMeshModels);
    }

    /// <summary>
    ///     The alternate <c>0e06</c> layouts are real surface variants: four character bases interleave
    ///     two UV channels, while 32 small surfaces carry triangle sequence numbers with no UV channel.
    ///     Both variants must preserve the declared triangle count; the dual form uses its normalized
    ///     second channel as the texture UV.
    /// </summary>
    [CorpusFact]
    public void AlternateSurfaceLayoutsPreserveTrianglesAndTextureUvs()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        var employee = paths.Build(AweGame.EmployeeOfTheMonth);
        Assert.SkipWhen(negatron is null || employee is null, "The Granny games are not staged.");

        var library = new GrannyTextureLibrary(negatron!.InstalledDir);
        var dualUvCases = new (
            string File, int Triangles, int Vertices, int Joints, bool Textured, Vector2[] FirstTriangle)[]
            {
                ("carlbase.grn", 532, 918, 34, true,
                [
                    new Vector2(0.12545691f, 0.01932621f), new Vector2(0.01392249f, 0.21434277f),
                    new Vector2(0.1747204f, 0.21440417f)
                ]),
                ("cindybase.grn", 502, 644, 32, true,
                [
                    new Vector2(0.9436869f, 0.051472783f), new Vector2(0.9923781f, 0.11423212f),
                    new Vector2(0.99248457f, 0.1329953f)
                ]),
                ("momybase.grn", 631, 843, 34, true,
                [
                    new Vector2(0.8033332f, 0.8618033f), new Vector2(0.8322381f, 0.8326707f),
                    new Vector2(0.8047329f, 0.8326707f)
                ]),
                ("sheenbase.grn", 521, 482, 23, true,
                [
                    new Vector2(0.97627974f, 0.79726166f), new Vector2(0.97750545f, 0.44393814f),
                    new Vector2(0.8653947f, 0.79764307f)
                ])
            };

        foreach (var item in dualUvCases)
        {
            var path = negatron.File($"grn/{item.File}");
            Assert.NotNull(path);
            var grn = GrannyFile.Parse(File.ReadAllBytes(path!), item.File);
            var document = GrnModelBuilder.Build(
                grn, Path.GetFileNameWithoutExtension(item.File), name => library.Resolve(path!, name));

            Assert.NotNull(document);
            Assert.Equal(item.Triangles, document!.TriangleCount);
            var primitive = Assert.Single(Assert.Single(document.Meshes).Primitives);
            Assert.Equal(item.Vertices, primitive.Vertices.Length);
            Assert.Equal(item.Joints, document.Skins[0].JointNodeIndices.Length);
            Assert.Equal(item.Textured ? 1 : 0, document.Textures.Count);
            Assert.Equal(item.Textured ? 0 : null, document.Materials[0].TextureIndex);
            var firstTriangle = primitive.Indices.Take(3)
                .Select(index => primitive.Vertices[index].TexCoord)
                .ToArray();
            Assert.Equal(3, firstTriangle.Length);
            for (var corner = 0; corner < 3; corner++)
            {
                Assert.True(Vector2.Distance(item.FirstTriangle[corner], firstTriangle[corner]) < 0.00001f,
                    $"{item.File} UV{corner}: expected {item.FirstTriangle[corner]}, got {firstTriangle[corner]}.");
            }
        }

        var noUvPath = employee!.File("models/items/icl2_model.grn");
        Assert.NotNull(noUvPath);
        var noUvGrn = GrannyFile.Parse(File.ReadAllBytes(noUvPath!), "icl2_model.grn");
        var noUvDocument = GrnModelBuilder.Build(noUvGrn, "icl2_model");

        Assert.NotNull(noUvDocument);
        Assert.Equal([756, 14], noUvDocument!.Meshes.Select(Triangles));
        Assert.All(noUvDocument.Meshes[1].Primitives.Single().Vertices,
            vertex => Assert.Equal(Vector2.Zero, vertex.TexCoord));

        static int Triangles(ModelMesh mesh)
        {
            return mesh.Primitives.Single().TriangleCount;
        }
    }

    /// <summary>
    ///     A separate clip's <c>0x1204</c> tracks decode one per bone, and a self-contained file — its mesh
    ///     and its own tracks together — recovers the file's bone/track permutation when asked, and stays
    ///     at bind when not (the default the level assembler relies on).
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
        SkinnedGlbAssert.IsSkinned(glb!, "jimmyscratch", joints + 1, joints, true);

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
    ///     All physical Granny files that carry mesh, skeleton and one track per bone animate and export.
    ///     A low-poly rigid parent/child seam can intentionally open at a joint, so the gate uses each
    ///     frame's 99th percentile as the broad-tear detector while retaining a generous cap on the
    ///     handful of hard seams.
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
    ///     Every one of the 1,063 Granny files parses — the container tree closes — and the model files
    ///     among them build a skinned mesh.
    /// </summary>
    [CorpusFact]
    public void EveryGrannyFileParsesAndTheModelsBuildAMesh()
    {
        Assert.SkipUnless(paths.GrannyGames.Count == 2, "The Granny games are not staged.");

        var parsed = 0;
        var models = 0;
        var meshes = 0;
        var triangles = 0;

        foreach (var build in paths.GrannyGames)
        {
            foreach (var file in build.Grn1Files)
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                parsed++;

                if (GrnModelBuilder.Build(grn, Path.GetFileNameWithoutExtension(file)) is { } document)
                {
                    models++;
                    meshes += document.Meshes.Count;
                    triangles += document.TriangleCount;
                    Assert.NotEmpty(document.Meshes);
                    Assert.Single(document.Skins);
                    Assert.Equal(document.Meshes.Count, document.Nodes.Count(node => node.MeshIndex is not null));
                    Assert.Equal(
                        document.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.TriangleCount)),
                        document.TriangleCount);
                    var declaredTriangles = grn.Body!.OfCode(0x0e06).Sum(record =>
                        record.Payload.Length >= 4
                            ? (long)BinaryPrimitives.ReadUInt32LittleEndian(record.Payload.Span)
                            : 0);
                    Assert.Equal((int)declaredTriangles, document.TriangleCount);

                    foreach (var primitive in document.Meshes.SelectMany(mesh => mesh.Primitives))
                    {
                        Assert.InRange(primitive.MaterialIndex, 0, document.Materials.Count - 1);
                        Assert.NotNull(primitive.VertexSkin);
                        Assert.Equal(primitive.Vertices.Length, primitive.VertexSkin!.Count);
                    }

                    foreach (var material in document.Materials)
                    {
                        if (material.TextureIndex is { } textureIndex)
                        {
                            Assert.InRange(textureIndex, 0, document.Textures.Count - 1);
                        }
                    }
                }
            }
        }

        Assert.Equal(ExpectedGrannyFiles, parsed);
        Assert.Equal(215, models);
        Assert.Equal(267, meshes);
        Assert.Equal(100_738, triangles);
    }
}