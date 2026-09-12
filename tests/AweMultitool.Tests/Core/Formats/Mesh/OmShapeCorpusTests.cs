using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>
///     Acceptance gates for the level-geometry formats. Exact counts are asserted so a partial parse
///     fails loudly rather than quietly reading fewer shapes.
/// </summary>
public sealed class OmShapeCorpusTests(TestPaths paths)
{
    private const int ExpectedShapes = 2155;
    private const int ExpectedMaterials = 2183;
    private const int ExpectedTexturedMaterials = 1097;

    /// <summary>Materials whose texture chunk is absent from their own container; see the test body.</summary>
    private const int ExpectedDanglingTextureLinks = 15;

    /// <summary>Polygons whose material chunk is absent from their own container; see the test body.</summary>
    private const int ExpectedDanglingMaterialPolygons = 1059;

    [CorpusFact]
    public void EveryShapeParsesAndConsumesItsChunkExactly()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var shapes = 0;
        var triangles = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            foreach (var entry in OmtFile.GetFileList(data))
            {
                if (entry.Directory != OmtFile.ShapeType)
                {
                    continue;
                }

                var payload = data.AsSpan((int)entry.Offset, (int)entry.Size);
                var shape = OmShapeFile.Parse(payload, entry.Name);

                Assert.Equal((int)entry.Size, shape.BytesConsumed);
                Assert.Equal(2, shape.Version);

                // Every polygon corner must address a real vertex and normal.
                foreach (var polygon in shape.Polygons)
                {
                    foreach (var corner in polygon.Vertices)
                    {
                        Assert.InRange(corner.VertexIndex, 0, shape.Vertices.Length - 1);
                        if (shape.Normals.Length > 0)
                        {
                            Assert.InRange(corner.NormalIndex, 0, shape.Normals.Length - 1);
                        }
                    }
                }

                triangles += shape.TriangleCount;
                shapes++;
            }
        }

        Assert.Equal(ExpectedShapes, shapes);
        Assert.True(triangles > 0, "Corpus produced no triangles.");
    }

    [CorpusFact]
    public void EveryMaterialParsesAndAlmostEveryTextureLinkResolves()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var materials = 0;
        var textured = 0;
        var dangling = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            var entries = OmtFile.GetFileList(data);
            var canvasIds = entries
                .Where(e => e.Directory == OmtFile.CanvasType)
                .Select(e => e.Id)
                .ToHashSet();

            foreach (var entry in entries)
            {
                if (entry.Directory != OmtFile.MaterialType)
                {
                    continue;
                }

                var payload = data.AsSpan((int)entry.Offset, (int)entry.Size);
                var material = OmMaterialFile.Parse(payload, entry.Name);

                Assert.Equal((int)entry.Size, material.BytesConsumed);

                if (material.TextureChunkId >= 0)
                {
                    textured++;
                    if (!canvasIds.Contains(material.TextureChunkId))
                    {
                        dangling++;
                    }
                }

                materials++;
            }
        }

        Assert.Equal(ExpectedMaterials, materials);
        Assert.Equal(ExpectedTexturedMaterials, textured);

        // The shipped art has a handful of materials pointing at canvases that were removed from
        // their container. The engine hits the same case — OMediaDBObjectStreamLink only binds when
        // the database actually holds the chunk — and renders them untextured, so consumers must
        // tolerate an unresolvable id rather than treat it as corruption.
        Assert.Equal(ExpectedDanglingTextureLinks, dangling);
    }

    /// <summary>
    ///     Polygons whose material link points at a chunk their container no longer holds never draw,
    ///     exactly like polygons with no material at all.
    /// </summary>
    /// <remarks>
    ///     The deletion is deliberate: `level5b.omt` carries an embedded phone-booth shape whose
    ///     material was removed because the `C3DPhoneBooth` entity draws the booth instead, and the
    ///     levels' `blockcrate`/`blockworld` hulls lost their shared placeholder material the same way.
    ///     A renderer that keeps these polygons puts white shells in four levels — the cacti of
    ///     `level5.omt` among them. The count is pinned so the invisible layer stays a decision rather
    ///     than drifting silently with parser changes.
    /// </remarks>
    [CorpusFact]
    public void PolygonsWithAnUnresolvableMaterialAreTheInvisibleLayer()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var danglingPolygons = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            var entries = OmtFile.GetFileList(data);
            var materialIds = entries
                .Where(e => e.Directory == OmtFile.MaterialType)
                .Select(e => e.Id)
                .ToHashSet();

            foreach (var entry in entries)
            {
                if (entry.Directory != OmtFile.ShapeType)
                {
                    continue;
                }

                var shape = OmShapeFile.Parse(data.AsSpan((int)entry.Offset, (int)entry.Size), entry.Name);
                danglingPolygons += shape.Polygons.Count(p =>
                    p.MaterialChunkId >= 0 && !materialIds.Contains(p.MaterialChunkId));

                // Every polygon in the game is one-sided, which is what lets the exporter cull
                // back faces globally. The artists doubled surfaces by hand instead — drawing both
                // sides of those makes them z-fight, so a two-sided polygon appearing here would
                // change the export policy and must not slip in silently.
                Assert.DoesNotContain(shape.Polygons, p => p.TwoSided);
            }
        }

        Assert.Equal(ExpectedDanglingMaterialPolygons, danglingPolygons);
    }

    /// <summary>
    ///     The format allows convex n-gons, but this game's authoring pipeline emitted triangles only.
    ///     Pinning that makes fan triangulation trivially safe here, and turns any future n-gon into a
    ///     visible test failure rather than a silently folded face.
    /// </summary>
    [CorpusFact]
    public void EveryPolygonIsATriangle()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var counts = new Dictionary<int, int>();

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            foreach (var entry in OmtFile.GetFileList(data))
            {
                if (entry.Directory != OmtFile.ShapeType)
                {
                    continue;
                }

                var shape = OmShapeFile.Parse(data.AsSpan((int)entry.Offset, (int)entry.Size), entry.Name);
                foreach (var polygon in shape.Polygons)
                {
                    var corners = polygon.Vertices.Length;
                    counts[corners] = counts.GetValueOrDefault(corners) + 1;
                }
            }
        }

        Assert.NotEmpty(counts);
        var summary = string.Join(", ", counts.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}-gon x{kv.Value}"));
        Assert.True(counts.Keys.All(corners => corners == 3), $"Expected only triangles, found {summary}.");
    }
}