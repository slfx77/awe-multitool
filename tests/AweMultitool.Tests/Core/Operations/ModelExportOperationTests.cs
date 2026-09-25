using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Media.Models;
using Slfx77.Multitool.Media.Models.Import;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks actual registered GLB execution with preserved interchange and prepared-viewer policies.</summary>
public sealed class ModelExportOperationTests
{
    /// <summary>Both prepared and interchange publication honor the same explicit replacement policy.</summary>
    /// <param name="prepared">Whether the input is already prepared for GUI export.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledReplacementPreservesExistingOutput(bool prepared)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var output = Path.Combine(directory.Root, "model.glb");
        byte[] existing = [9, 7, 2];
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(output, existing, token);
        var document = Model();
        var request = prepared
            ? new ModelExportRequest(new ModelPreviewPreparation(document, 1), directory.Root, "model") { Overwrite = false }
            : new ModelExportRequest(document, directory.Root, "model") { Overwrite = false };

        await Assert.ThrowsAsync<IOException>(() => AweOperations.ExportModelAsync(request, token));
        Assert.Equal(existing, await File.ReadAllBytesAsync(output, token));
        Assert.Single(Directory.GetFiles(directory.Root));
    }

    /// <summary>CLI document requests preserve existing interchange bytes and triangle accounting.</summary>
    [Fact]
    public async Task InterchangeOperationMatchesExistingExporter()
    {
        using var fixture = new ModelExportTestDirectory();
        var document = Model();
        var expected = GltfModelExporter.Save(document, Path.Combine(fixture.Root, "existing"), "model",
            TestContext.Current.CancellationToken);
        var request = new ModelExportRequest(document, Path.Combine(fixture.Root, "operation"), "model");
        Assert.Equal(GltfExportIntent.Interchange, request.Intent);
        var result = await AweOperations.ExportModelAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(expected.Triangles, result.Triangles);
        Assert.Equal(Path.Combine(fixture.Root, "operation", "model.glb"), result.OutputPath);
        Assert.Equal(await File.ReadAllBytesAsync(expected.OutputPath!, TestContext.Current.CancellationToken),
            await File.ReadAllBytesAsync(result.OutputPath!, TestContext.Current.CancellationToken));
    }

    /// <summary>Prepared GUI requests reuse successful viewer serialization and its exact triangle result.</summary>
    [Fact]
    public async Task PreparedViewerBytesAndCountsAreReused()
    {
        using var fixture = new ModelExportTestDirectory();
        var document = Model();
        var bytes = GltfModelExporter.BuildGlbBytes(document).GlbBytes!;
        var calls = 0;
        var prepared = new ModelPreviewPreparation(document, 1, export: _ =>
        {
            calls++;
            return (bytes, 17);
        });
        var request = new ModelExportRequest(prepared, fixture.Root, "model");
        Assert.Equal(GltfExportIntent.Viewer, request.Intent);
        var first = await AweOperations.ExportModelAsync(request, TestContext.Current.CancellationToken);
        var second = await AweOperations.ExportModelAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        Assert.Equal(first, second);
        Assert.Equal(17, second.Triangles);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(second.OutputPath!, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(fixture.Root));
    }

    /// <summary>Direct GLB preparation publishes exact source bytes without rebuilding a model.</summary>
    [Fact]
    public async Task DirectGlbBypassesModelEncoding()
    {
        using var fixture = new ModelExportTestDirectory();
        var bytes = GltfModelExporter.BuildGlbBytes(Model()).GlbBytes!;
        var prepared = new ModelPreviewPreparation(null, 1, bytes,
            _ => throw new InvalidOperationException("Direct GLB must not be encoded again."));
        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, fixture.Root, "direct"),
            TestContext.Current.CancellationToken);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.OutputPath!, TestContext.Current.CancellationToken));
        Assert.Equal(prepared.Triangles, result.Triangles);
    }

    /// <summary>Deferred ASE exports preserve existing geometry and materials while adding explicit appearance-derivation metadata.</summary>
    [Fact]
    public async Task DeferredSourceUsesCapturedAseAndPrivatePreparation()
    {
        using var fixture = new ModelExportTestDirectory();
        var source = new ModelPreviewRequest(ModelSource.Ase, SourcePath(), "captured model");
        var request = new ModelExportRequest(source, null, fixture.Root, "deferred");
        Assert.Same(source, request.Source);
        Assert.Equal(GltfExportIntent.Viewer, request.Intent);
        Assert.False(Directory.Exists(fixture.Root));
        var result = await AweOperations.ExportModelAsync(request, TestContext.Current.CancellationToken);
        var expected = GltfModelExporter.BuildGlbBytes(Model());
        Assert.Equal(expected.Triangles, result.Triangles);
        Assert.Equal(Path.Combine(fixture.Root, "deferred.glb"), result.OutputPath);
        var bytes = await File.ReadAllBytesAsync(result.OutputPath!, TestContext.Current.CancellationToken);
        Assert.Equal("awt-ase-appearance-v1", ModelRoot.ParseGLB(bytes).Extras!["aweAseAppearanceProfile"]!.GetValue<string>());
        var prior = SceneGlbImporter.Read(expected.GlbBytes!, "previous", cancellationToken: TestContext.Current.CancellationToken);
        var actual = SceneGlbImporter.Read(bytes, "current", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(prior.Nodes.Select(node => (node.Name, node.LocalTransform, node.MeshIndex)),
            actual.Nodes.Select(node => (node.Name, node.LocalTransform, node.MeshIndex)));
        Assert.Equal(prior.Materials.Select(material => (material.Name, material.BaseColor, material.Unlit, material.AlphaMode, material.DoubleSided)),
            actual.Materials.Select(material => (material.Name, material.BaseColor, material.Unlit, material.AlphaMode, material.DoubleSided)));
        Assert.Equal(prior.Meshes.Count, actual.Meshes.Count);
        for (var meshIndex = 0; meshIndex < prior.Meshes.Count; meshIndex++)
        {
            var before = Assert.Single(prior.Meshes[meshIndex].Primitives);
            var after = Assert.Single(actual.Meshes[meshIndex].Primitives);
            Assert.Equal(before.MaterialIndex, after.MaterialIndex);
            Assert.Equal(before.Vertices, after.Vertices);
            Assert.Equal(before.Indices, after.Indices);
        }
    }

    /// <summary>Both input policies preserve no-geometry results without creating an empty destination directory.</summary>
    [Fact]
    public async Task EmptyGeometryDoesNotCreateOutput()
    {
        using var fixture = new ModelExportTestDirectory();
        var interchange = await AweOperations.ExportModelAsync(
            new ModelExportRequest(new LegacyModelDocument { Name = "empty" }, fixture.Root, "empty"), TestContext.Current.CancellationToken);
        var viewer = await AweOperations.ExportModelAsync(
            new ModelExportRequest(new ModelPreviewPreparation(null, 1), fixture.Root, "empty"), TestContext.Current.CancellationToken);
        Assert.Equal(new ModelExportResult(null, 0), interchange);
        Assert.Equal(interchange, viewer);
        Assert.False(Directory.Exists(fixture.Root));
    }

    /// <summary>Cancellation before dispatch performs no encoding or writes and retains the caller token.</summary>
    [Fact]
    public async Task CanceledOperationDoesNotInvokePreparation()
    {
        using var fixture = new ModelExportTestDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var prepared = new ModelPreviewPreparation(Model(), 1,
            export: _ => throw new InvalidOperationException("Canceled export must not encode."));
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportModelAsync(
            new ModelExportRequest(prepared, fixture.Root, "model"), cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.False(Directory.Exists(fixture.Root));
    }

    /// <summary>Encoding failure preserves the old destination and permits a successful retry through the same registry.</summary>
    [Fact]
    public async Task EncodingFailurePreservesExistingFileAndRetry()
    {
        using var fixture = new ModelExportTestDirectory();
        Directory.CreateDirectory(fixture.Root);
        var destination = Path.Combine(fixture.Root, "model.glb");
        byte[] original = [1, 2, 3];
        await File.WriteAllBytesAsync(destination, original, TestContext.Current.CancellationToken);
        var document = Model();
        var bytes = GltfModelExporter.BuildGlbBytes(document).GlbBytes!;
        var calls = 0;
        var expected = new InvalidDataException("Synthetic model encoding failure.");
        var prepared = new ModelPreviewPreparation(document, 1, export: _ =>
        {
            if (++calls == 1) throw expected;
            return (bytes, document.TriangleCount);
        });
        var request = new ModelExportRequest(prepared, fixture.Root, "model");
        Assert.Same(expected, await Assert.ThrowsAsync<InvalidDataException>(() =>
            AweOperations.ExportModelAsync(request, TestContext.Current.CancellationToken)));
        Assert.Equal(original, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(fixture.Root));
        await AweOperations.ExportModelAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal(2, calls);
    }

    /// <summary>Cancellation raised during synchronous encoding cannot replace an earlier completed output.</summary>
    [Fact]
    public async Task CancellationDuringEncodingPreservesExistingFile()
    {
        using var fixture = new ModelExportTestDirectory();
        Directory.CreateDirectory(fixture.Root);
        var destination = Path.Combine(fixture.Root, "model.glb");
        await File.WriteAllBytesAsync(destination, new byte[] { 4, 5, 6 }, TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        var document = Model();
        var encoded = GltfModelExporter.BuildGlbBytes(document);
        var prepared = new ModelPreviewPreparation(document, 1, export: _ =>
        {
            cancellation.Cancel();
            return encoded;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportModelAsync(
            new ModelExportRequest(prepared, fixture.Root, "model"), cancellation.Token));
        Assert.Equal(new byte[] { 4, 5, 6 }, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(fixture.Root));
    }

    /// <summary>Builds the committed synthetic ASE through the production parser.</summary>
    private static LegacyModelDocument Model() => AseSceneBuilder.Build(AseParser.ParseFile(SourcePath()));

    /// <summary>Locates the committed synthetic source without relying on private corpora.</summary>
    private static string SourcePath() => Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase");
}
