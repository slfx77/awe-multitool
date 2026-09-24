using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks native document admission independently of deferred viewer/export GLB production.</summary>
public sealed class ModelPreviewPreparationTests
{
    /// <summary>Direct native scenes remain available without a legacy document and share one successful lazy viewer/file encoding.</summary>
    [Fact]
    public void DirectSharedSceneRetainsIdentityAndReusesLazyExport()
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(Fixture(), out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var preparation = ModelPreviewPreparation.FromScene(scene!, 7, TestContext.Current.CancellationToken);
        Assert.Null(preparation.Document);
        Assert.Same(scene, preparation.SharedScene);
        Assert.True(preparation.HasContent);
        Assert.Equal(7, preparation.Frames);
        Assert.Equal(2, preparation.Triangles);
        Assert.True(preparation.SourceGlbSha256.IsEmpty);
        var viewer = preparation.GetGlb(TestContext.Current.CancellationToken);
        Assert.NotNull(viewer.Glb);
        Assert.Equal(2, viewer.Triangles);
        Assert.Same(viewer.Glb, preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Same(viewer.Glb, preparation.GetExportGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Same(scene, preparation.SharedScene);
        SceneValidation.Validate(scene!, TestContext.Current.CancellationToken);
    }

    /// <summary>Cancellation rejects direct preparation or an export request without discarding a retained native scene.</summary>
    [Fact]
    public void DirectSharedSceneCancellationPreservesUncanceledRetry()
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(Fixture(), out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var preparation = ModelPreviewPreparation.FromScene(scene!, 1, TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => ModelPreviewPreparation.FromScene(scene!, 1, cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => preparation.GetGlb(cancellation.Token));
        Assert.Same(scene, preparation.SharedScene);
        Assert.NotNull(preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
    }

    /// <summary>The real ASE fixture reaches the existing native admission path even when GLB export cannot succeed.</summary>
    [Fact]
    public void NativeAdmissionDoesNotInvokeExporter()
    {
        var document = Fixture();
        var preparation = new ModelPreviewPreparation(document, 1,
            export: _ => throw new InvalidOperationException("GLB must not be required for native admission."));
        Assert.Same(document, preparation.Document);
        Assert.True(preparation.HasContent);
        Assert.Equal(document.TriangleCount, preparation.Triangles);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(preparation.Document!, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal(2, scene.Nodes.Count);
        Assert.Equal(2, scene.Scenes[0].RootNodeIndices.Count);
    }

    /// <summary>Deferred output remains byte-identical to the existing writer and does not alter the prepared source geometry.</summary>
    [Fact]
    public void RealExportMatchesExistingWriter()
    {
        var document = Fixture();
        var vertices = document.Meshes.SelectMany(static mesh => mesh.Primitives)
            .SelectMany(static primitive => primitive.Vertices).ToArray();
        var expected = GltfModelExporter.BuildGlbBytes(document);
        var preparation = new ModelPreviewPreparation(document, 1);
        var actual = preparation.GetGlb(TestContext.Current.CancellationToken);
        Assert.NotNull(actual.Glb);
        Assert.Equal(expected.GlbBytes, actual.Glb);
        Assert.Equal(expected.Triangles, actual.Triangles);
        Assert.Same(document, preparation.Document);
        Assert.Equal(vertices, document.Meshes.SelectMany(static mesh => mesh.Primitives)
            .SelectMany(static primitive => primitive.Vertices).ToArray());
    }

    /// <summary>Native metadata access costs no export and successive fallback/export requests share successful output.</summary>
    [Fact]
    public void SuccessfulExportIsReusedWithoutReplacingDocument()
    {
        var document = Fixture();
        var before = document.TriangleCount;
        byte[] bytes = [1, 2, 3];
        var calls = 0;
        var preparation = new ModelPreviewPreparation(document, 7, export: input =>
        {
            Assert.Same(document, input);
            calls++;
            return (bytes, 17);
        });
        Assert.Equal(7, preparation.Frames);
        Assert.Equal(before, preparation.Triangles);
        Assert.Equal(0, calls);
        var first = preparation.GetGlb(TestContext.Current.CancellationToken);
        var second = preparation.GetGlb(TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        Assert.Same(bytes, first.Glb);
        Assert.Same(first.Glb, second.Glb);
        Assert.Equal(17, preparation.Triangles);
        Assert.Equal(before, document.TriangleCount);
    }

    /// <summary>A failed export keeps the complete document available and permits a later successful export.</summary>
    [Fact]
    public void FailedExportDoesNotPoisonRetry()
    {
        var document = Fixture();
        var expected = new InvalidDataException("Expected synthetic exporter failure.");
        var calls = 0;
        byte[] bytes = [42];
        var preparation = new ModelPreviewPreparation(document, 1, export: _ =>
        {
            calls++;
            if (calls == 1) throw expected;
            return (bytes, 2);
        });
        Assert.Same(expected, Assert.Throws<InvalidDataException>(() =>
            preparation.GetGlb(TestContext.Current.CancellationToken)));
        Assert.Same(document, preparation.Document);
        Assert.True(preparation.HasContent);
        Assert.Same(bytes, preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Equal(2, calls);
    }

    /// <summary>Cancellation before serialization invokes no writer and preserves the exact caller token.</summary>
    [Fact]
    public void CanceledRequestDoesNotInvokeExporter()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var preparation = new ModelPreviewPreparation(Fixture(), 1,
            export: _ => throw new InvalidOperationException("Canceled export must not run."));
        var failure = Assert.Throws<OperationCanceledException>(() => preparation.GetGlb(cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    /// <summary>A writer finishing after cancellation cannot publish its result or prevent an uncanceled retry.</summary>
    [Fact]
    public void CancellationDuringWriterDoesNotCacheOutput()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var document = Fixture();
        var preparation = new ModelPreviewPreparation(document, 1, export: _ =>
        {
            calls++;
            if (calls == 1) cancellation.Cancel();
            return (new byte[] { (byte)calls }, calls);
        });
        var failure = Assert.Throws<OperationCanceledException>(() => preparation.GetGlb(cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Same(document, preparation.Document);
        var actual = preparation.GetGlb(TestContext.Current.CancellationToken);
        Assert.Equal((byte)2, Assert.Single(actual.Glb!));
        Assert.Equal(2, calls);
    }

    /// <summary>Validated direct GLB input keeps its exact bytes and bypasses model rebuilding.</summary>
    [Fact]
    public void DirectGlbIsPassedThrough()
    {
        var bytes = GltfModelExporter.BuildGlbBytes(Fixture()).GlbBytes!;
        var preparation = new ModelPreviewPreparation(null, 1, bytes,
            _ => throw new InvalidOperationException("Direct GLB must never be rebuilt."));
        Assert.Null(preparation.Document);
        Assert.True(preparation.HasContent);
        Assert.Same(bytes, preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
    }

    /// <summary>The writer's successful no-geometry result remains null and is not repeatedly rebuilt.</summary>
    [Fact]
    public void NoGeometryResultIsRetained()
    {
        var calls = 0;
        var preparation = new ModelPreviewPreparation(new LegacyModelDocument { Name = "empty" }, 1, export: _ =>
        {
            calls++;
            return (null, 0);
        });
        Assert.Null(preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Null(preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
        Assert.Equal(1, calls);
    }

    /// <summary>Absent parser geometry has no native/export payload and never asks a writer to synthesize one.</summary>
    [Fact]
    public void AbsentDocumentDoesNotInvokeExporter()
    {
        var preparation = new ModelPreviewPreparation(null, 1,
            export: _ => throw new InvalidOperationException("Missing geometry must not be exported."));
        Assert.False(preparation.HasContent);
        Assert.Null(preparation.GetGlb(TestContext.Current.CancellationToken).Glb);
    }

    /// <summary>Reads the committed synthetic ASE used by the existing native admission and interactive parity route.</summary>
    /// <returns>Completed geometry and material data without GLB serialization.</returns>
    private static LegacyModelDocument Fixture() => AseSceneBuilder.Build(AseParser.ParseFile(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase")));
}
