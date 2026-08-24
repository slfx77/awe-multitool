using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>
/// End-to-end gates for the geometry pipeline: OMT container to glTF binary.
/// </summary>
public sealed class GltfExportCorpusTests(TestPaths paths)
{
    private const int ExpectedGeometryContainers = 49;
    /// <summary>
    /// Drawn triangles only. Polygons with a null material are collision volumes the engine never
    /// renders, and polygons whose material link dangles are the same invisible layer; both are
    /// excluded by default. Including everything yields 66,731, and keeping only the dangling
    /// 1,059 yields the 60,675 this gate pinned before they were recognised.
    /// </summary>
    private const int ExpectedTriangles = 59_616;

    [CorpusFact]
    public void EveryGeometryContainerExportsToAValidGlb()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var containers = 0;
        var triangles = 0;

        foreach (var file in paths.OmtFiles)
        {
            var data = File.ReadAllBytes(file);
            if (!OmtFile.GetFileList(data).Any(e => e.Directory == OmtFile.ShapeType))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file);
            var document = OmSceneBuilder.BuildScene(data, stem);
            var (glb, exported) = GltfModelExporter.BuildGlbBytes(document);

            Assert.NotNull(glb);
            GlbAssert.IsValid(glb!, stem);

            // The exporter must not silently drop geometry the parser found.
            Assert.Equal(document.TriangleCount, exported);

            triangles += exported;
            containers++;
        }

        Assert.Equal(ExpectedGeometryContainers, containers);
        Assert.Equal(ExpectedTriangles, triangles);
    }

    [CorpusFact]
    public void LevelGeometryIsTexturedAndCarriesUvs()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var level = paths.OmtFiles.FirstOrDefault(
            f => string.Equals(Path.GetFileName(f), "level1.omt", StringComparison.OrdinalIgnoreCase));
        Assert.SkipWhen(level is null, "level1.omt not present.");

        var document = OmSceneBuilder.BuildScene(File.ReadAllBytes(level!), "level1");

        Assert.NotEmpty(document.Meshes);
        Assert.NotEmpty(document.Textures);

        // Every texture must be a real PNG, since that is what gets embedded in the GLB.
        foreach (var texture in document.Textures)
        {
            Assert.True(texture.PngBytes.Length > 8, $"Texture '{texture.Name}' is empty.");
            Assert.Equal<byte>([0x89, 0x50, 0x4E, 0x47], texture.PngBytes[..4]);
        }

        // Level geometry carries UVs; that is what separates it from the ASE character meshes.
        var uvBearing = document.Meshes
            .SelectMany(m => m.Primitives)
            .Count(p => p.Vertices.Any(v => v.TexCoord != System.Numerics.Vector2.Zero));
        Assert.True(uvBearing > 0, "No level primitive carried texture coordinates.");

        // Materials must reference textures that exist.
        foreach (var material in document.Materials)
        {
            if (material.TextureIndex is { } index)
            {
                Assert.InRange(index, 0, document.Textures.Count - 1);
            }
        }
    }

}
