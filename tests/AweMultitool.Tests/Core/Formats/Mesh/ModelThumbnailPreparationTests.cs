using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Verifies that real model preparation invalidates artwork on exact primary and companion changes.</summary>
public sealed class ModelThumbnailPreparationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("awt-model-content-").FullName;

    /// <summary>Removes only this fixture's immediate child of the platform temporary directory.</summary>
    public void Dispose()
    {
        var target = Path.GetFullPath(_root);
        var temporaryRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        Assert.Equal(temporaryRoot, Path.GetDirectoryName(target),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Assert.StartsWith("awt-model-content-", Path.GetFileName(target), StringComparison.Ordinal);
        Directory.Delete(target, true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Same-length primary edits invalidate persisted artwork even when the original write timestamp is restored.</summary>
    [Fact]
    public void ExactPrimaryContentChangesWithoutMetadataChanges()
    {
        var path = WriteAse("bennystop.ASE", true);
        var original = Prepare(path);
        var timestamp = File.GetLastWriteTimeUtc(path);
        var length = new FileInfo(path).Length;
        File.WriteAllText(path, File.ReadAllText(path).Replace("*MESH_VERTEX 1 1 0 0", "*MESH_VERTEX 1 2 0 0", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path, timestamp);
        var changed = Prepare(path);
        Assert.Equal(length, new FileInfo(path).Length);
        Assert.NotEqual(original.ContentHash, changed.ContentHash);
        Assert.Equal(changed.ContentHash, Prepare(path).ContentHash);
        Assert.NotEqual(original.Model.SharedScene!.Meshes[0].Primitives[0].Vertices.Max(vertex => vertex.Position.X),
            changed.Model.SharedScene!.Meshes[0].Primitives[0].Vertices.Max(vertex => vertex.Position.X));
    }

    /// <summary>A texture-less animation borrows its donor's surface and invalidates when that donor changes.</summary>
    [Fact]
    public void BorrowedSurfaceChangeUpdatesContentAndGeometry()
    {
        var donor = WriteAse("bennystop.ASE", true, "0.25");
        var path = WriteAse("bennywalk.ASE", false);
        var original = Prepare(path);
        var timestamp = File.GetLastWriteTimeUtc(donor);
        File.WriteAllText(donor, File.ReadAllText(donor).Replace("0.25", "0.75", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(donor, timestamp);
        var changed = Prepare(path);
        Assert.NotEqual(original.ContentHash, changed.ContentHash);
        Assert.Equal(0.25f, original.Model.SharedScene!.Meshes[0].Primitives[0].Vertices.Max(vertex => vertex.TexCoord.X));
        Assert.Equal(0.75f, changed.Model.SharedScene!.Meshes[0].Primitives[0].Vertices.Max(vertex => vertex.TexCoord.X));
        Assert.Equal(changed.ContentHash, Prepare(path).ContentHash);
    }

    /// <summary>Newly available class-bound art and later pixel changes both invalidate without changing the model.</summary>
    [Fact]
    public void MissingAndReplacedBoundTextureChangeTheDigest()
    {
        var path = WriteAse("bennystop.ASE", true);
        var missing = Prepare(path);
        Assert.Empty(missing.Model.SharedScene!.Images);
        var png = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "png")).FullName, "benny.png");
        File.WriteAllBytes(png, ImageWriter.WritePngToMemory(1, 1, [255, 0, 0, 255]));
        var red = Prepare(path);
        Assert.Single(red.Model.SharedScene!.Images);
        Assert.NotEqual(missing.ContentHash, red.ContentHash);
        var timestamp = File.GetLastWriteTimeUtc(png);
        File.WriteAllBytes(png, ImageWriter.WritePngToMemory(1, 1, [0, 0, 255, 255]));
        File.SetLastWriteTimeUtc(png, timestamp);
        var blue = Prepare(path);
        Assert.NotEqual(red.ContentHash, blue.ContentHash);
        Assert.Equal(blue.ContentHash, Prepare(path).ContentHash);
        Assert.NotEqual(red.Model.SharedScene.Images[0].CopyContent(), blue.Model.SharedScene!.Images[0].CopyContent());
    }

    /// <summary>Cancellation is observed before file discovery and does not publish a partial fingerprint.</summary>
    [Fact]
    public void CanceledPreparationDoesNotReadMissingSources()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => ModelPreviewBuilder.PrepareThumbnail(
            new ModelPreviewRequest(ModelSource.Ase, Path.Combine(_root, "missing.ASE"), "missing"), _root, canceled.Token));
    }

    /// <summary>Independently opened sources use the inspector's installed-root resolution instead of limiting art to the model directory.</summary>
    [Fact]
    public void DirectSourceKeepsInstalledTextureLookup()
    {
        var path = WriteAse(Path.Combine("ase", "bennystop.ASE"), true);
        var png = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "png")).FullName, "benny.png");
        File.WriteAllBytes(png, ImageWriter.WritePngToMemory(1, 1, [255, 0, 0, 255]));
        var request = new ModelPreviewRequest(ModelSource.Ase, path, "Benny");
        var direct = ModelPreviewBuilder.PrepareThumbnail(request, null, TestContext.Current.CancellationToken);
        var catalog = Prepare(path);
        Assert.Null(direct.Model.Document);
        Assert.Single(direct.Model.SharedScene!.Images);
        Assert.Equal(catalog.ContentHash, direct.ContentHash);
        Assert.Equal(catalog.Model.SharedScene!.Images[0].CopyContent(), direct.Model.SharedScene.Images[0].CopyContent());
    }

    /// <summary>Invokes the same private-context builder used by the actual Models gallery.</summary>
    /// <param name="path">The exact model or selected animation file.</param>
    /// <returns>A renderable triangle and complete bounded same-read identity.</returns>
    private ModelThumbnailPreparation Prepare(string path)
    {
        var result = ModelPreviewBuilder.PrepareThumbnail(new ModelPreviewRequest(ModelSource.Ase, path, "Benny"),
            _root, TestContext.Current.CancellationToken);
        Assert.Equal(32, result.ContentHash?.Length);
        Assert.Null(result.Model.Document);
        Assert.NotNull(result.Model.SharedScene);
        Assert.Equal(1, result.Model.Triangles);
        Assert.Equal(1, result.Model.SharedScene.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => primitive.Indices.Count / 3)));
        return result;
    }

    /// <summary>Writes one triangle with optional donor UVs using names with an existing engine texture binding.</summary>
    /// <param name="name">Physical ASE filename.</param>
    /// <param name="surface">Whether this source supplies texture coordinates.</param>
    /// <param name="maximumU">The surface's exact invariant U extent.</param>
    /// <returns>The source fixture's absolute path.</returns>
    private string WriteAse(string name, bool surface, string maximumU = "1")
    {
        var mapping = surface ? $$"""
            *MESH_NUMTVERTEX 3
            *MESH_TVERTLIST {
                *MESH_TVERT 0 0 0 0
                *MESH_TVERT 1 {{maximumU}} 0 0
                *MESH_TVERT 2 0 1 0
            }
            *MESH_NUMTVFACES 1
            *MESH_TFACELIST {
                *MESH_TFACE 0 0 1 2
            }
            """ : "";
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $$"""
            *3DSMAX_ASCIIEXPORT 200
            *GEOMOBJECT {
                *NODE_NAME "triangle"
                *MESH {
                    *TIMEVALUE 0
                    *MESH_NUMVERTEX 3
                    *MESH_NUMFACES 1
                    *MESH_VERTEX_LIST {
                        *MESH_VERTEX 0 0 0 0
                        *MESH_VERTEX 1 1 0 0
                        *MESH_VERTEX 2 0 1 0
                    }
                    *MESH_FACE_LIST {
                        *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1
                    }
                    {{mapping}}
                }
            }
            """);
        return path;
    }
}
