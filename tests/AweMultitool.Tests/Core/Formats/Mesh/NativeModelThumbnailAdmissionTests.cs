using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises the gallery's portable admission against real ASE geometry and retained original GLB bytes.</summary>
public sealed class NativeModelThumbnailAdmissionTests
{
    /// <summary>Multi-scene artwork selects scene zero while retaining unrelated roots, duplicate labels and diagnostics.</summary>
    [Fact]
    public void MultipleModelScenesUseFirstRootsWithoutExportOrSourceMutation()
    {
        var document = MultipleSceneFixture();
        var diagnostic = new SceneDiagnostic("fixture.warning", DocumentText.Raw("Original warning"));
        document.Diagnostics.Add(diagnostic);
        var preparation = Prepare(document);
        var token = TestContext.Current.CancellationToken;

        Assert.True(NativeModelThumbnailAdmission.TryAdmit(preparation, out var scene, out var index, out var reason, token), reason);
        Assert.Equal(0, index);
        Assert.Equal(0, scene.DefaultSceneIndex);
        Assert.Equal(3, scene.Scenes.Count);
        Assert.Equal(scene.Scenes[0].Name, scene.Scenes[1].Name);
        Assert.Equal(0, Assert.Single(scene.Scenes[0].RootNodeIndices));
        Assert.Equal(1, Assert.Single(scene.Scenes[1].RootNodeIndices));
        Assert.Empty(scene.Scenes[2].RootNodeIndices);
        Assert.Same(diagnostic, Assert.Single(scene.Diagnostics));
        var bounds = NativeModelPreviewAdmission.Measure(scene, index, token);
        Assert.Equal(new Vector3(-3, -1, 0), bounds.Minimum);
        Assert.Equal(new Vector3(-1, 1, 0), bounds.Maximum);
        Assert.Equal(new Vector3(3, 1, 0), NativeModelPreviewAdmission.Measure(scene, 1, token).Maximum);
        Assert.Same(document, preparation.Document);
        Assert.Equal(0, Assert.Single(document.Scenes[0].RootNodeIndices));
        Assert.Equal(1, Assert.Single(document.Scenes[1].RootNodeIndices));

        document.Scenes[1].RootNodeIndices.Clear();
        Assert.Equal(1, Assert.Single(scene.Scenes[1].RootNodeIndices));
    }

    /// <summary>The thumbnail adapter preserves the existing one-scene and implicit-root geometry policies.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryAndImplicitScenesKeepTheirOriginalFraming(bool implicitRoots)
    {
        var document = Fixture();
        if (implicitRoots) document.Scenes.Clear();
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(Prepare(document), out var scene, out var index, out var reason, token), reason);
        Assert.Equal(0, index);
        Assert.Single(scene.Scenes);
        var bounds = NativeModelPreviewAdmission.Measure(scene, index, token);
        Assert.Equal(new Vector3(-3, -1, 0), bounds.Minimum);
        Assert.Equal(new Vector3(3, 1, 0), bounds.Maximum);
    }

    /// <summary>An empty authored default reports its limitation instead of silently selecting another scene.</summary>
    [Fact]
    public void EmptyModelDefaultDoesNotFallThroughToPopulatedScene()
    {
        var document = MultipleSceneFixture();
        document.Scenes[0].RootNodeIndices.Clear();
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(Prepare(document), out var scene, out var index, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.Equal(0, index);
        Assert.Contains("geometry", reason, StringComparison.Ordinal);
        Assert.Equal(1, Assert.Single(document.Scenes[1].RootNodeIndices));
    }

    /// <summary>Selecting a supported default cannot bypass the existing whole-source native material policy.</summary>
    [Fact]
    public void UnsupportedUnselectedMaterialStillRejectsModel()
    {
        var document = MultipleSceneFixture();
        document.Materials.Add(new RenderMaterial { Name = "unselected lit material", Unlit = false });
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(Prepare(document), out var scene, out _, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.Contains("unlit", reason, StringComparison.Ordinal);
    }

    /// <summary>Source-declared missing native behavior remains the exact fallback reason after scene selection.</summary>
    [Fact]
    public void SourceNativeLimitationIsNotLost()
    {
        var document = MultipleSceneFixture();
        const string limitation = "Fixture source behavior is unavailable.";
        document.NativePreviewLimitations.Add(limitation);
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(Prepare(document), out var scene, out _, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.Contains(limitation, reason, StringComparison.Ordinal);
    }

    /// <summary>Imported default ordinals control bounds without rewriting scene order or original export bytes.</summary>
    [Theory]
    [InlineData(0, -3, -1)]
    [InlineData(1, 1, 3)]
    public void ImportedDefaultRetainsOriginalSceneAndBytes(int defaultScene, float minimumX, float maximumX)
    {
        var bytes = ImportedFixture(defaultScene);
        var token = TestContext.Current.CancellationToken;
        var preparation = ModelPreviewPreparation.FromGlb(bytes, "multiple", "fixture:multiple.glb", token);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(preparation, out var scene, out var index, out var reason, token), reason);
        Assert.Same(preparation.SharedScene, scene);
        Assert.Equal(defaultScene, index);
        Assert.Equal(defaultScene, scene.DefaultSceneIndex);
        Assert.Equal(3, scene.Scenes.Count);
        Assert.Equal(scene.Scenes[0].Name, scene.Scenes[1].Name);
        Assert.Empty(scene.Scenes[2].RootNodeIndices);
        Assert.Equal("fixture:multiple.glb", scene.SourceIdentity);
        var bounds = NativeModelPreviewAdmission.Measure(scene, index, token);
        Assert.Equal(new Vector3(minimumX, -1, 0), bounds.Minimum);
        Assert.Equal(new Vector3(maximumX, 1, 0), bounds.Maximum);
        Assert.Same(bytes, preparation.GetGlb(token).Glb);
        Assert.Same(bytes, preparation.GetExportGlb(token).Glb);
    }

    /// <summary>An imported empty nonzero default remains diagnostic-only even when other scenes have geometry.</summary>
    [Fact]
    public void EmptyImportedDefaultDoesNotFallThrough()
    {
        var bytes = ImportedFixture(2);
        var token = TestContext.Current.CancellationToken;
        var preparation = ModelPreviewPreparation.FromGlb(bytes, "empty default", null, token);
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(preparation, out var scene, out var index, out var reason, token));
        Assert.Null(scene);
        Assert.Equal(2, index);
        Assert.Contains("geometry", reason, StringComparison.Ordinal);
        Assert.Equal(2, preparation.SharedScene!.DefaultSceneIndex);
        Assert.Same(bytes, preparation.GetGlb(token).Glb);
    }

    /// <summary>An unsupported original GLB retains the importer's exact reason and original bytes.</summary>
    [Fact]
    public void UnsupportedGlbRetainsImportReason()
    {
        const string extension = "MULTITOOL_unknown_required";
        var bytes = RewriteJson(ImportedFixture(1), json =>
        {
            var used = json["extensionsUsed"] as JsonArray ?? new JsonArray();
            if (used.Parent is null) json["extensionsUsed"] = used;
            used.Add((JsonNode)JsonValue.Create(extension)!);
            var required = json["extensionsRequired"] as JsonArray ?? new JsonArray();
            if (required.Parent is null) json["extensionsRequired"] = required;
            required.Add((JsonNode)JsonValue.Create(extension)!);
            json["extensions"] = new JsonObject { [extension] = new JsonObject() };
        });
        var token = TestContext.Current.CancellationToken;
        var preparation = ModelPreviewPreparation.FromGlb(bytes, "unsupported", null, token);
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(preparation, out var scene, out _, out var reason, token));
        Assert.Null(scene);
        Assert.Equal(preparation.NativeUnsupportedReason, reason);
        Assert.Contains(extension, reason, StringComparison.Ordinal);
        Assert.Same(bytes, preparation.GetGlb(token).Glb);
    }

    /// <summary>Cancellation takes precedence for model, imported and absent sources without invoking export.</summary>
    [Fact]
    public void CancellationPrecedesEveryAdmissionBranch()
    {
        var token = new CancellationToken(canceled: true);
        ModelPreviewPreparation[] preparations =
        [
            Prepare(MultipleSceneFixture()),
            ModelPreviewPreparation.FromGlb(ImportedFixture(1), "multiple", null, TestContext.Current.CancellationToken),
            Prepare(null)
        ];
        foreach (var preparation in preparations)
        {
            var failure = Assert.Throws<OperationCanceledException>(() =>
                NativeModelThumbnailAdmission.TryAdmit(preparation, out _, out _, out _, token));
            Assert.Equal(token, failure.CancellationToken);
        }
    }

    /// <summary>Absent source geometry remains a no-art result without inventing a document or fallback reason.</summary>
    [Fact]
    public void AbsentModelDoesNotSynthesizeScene()
    {
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(Prepare(null), out var scene, out _, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.Null(reason);
    }

    /// <summary>Wraps parser output with a writer that proves thumbnail admission needs no interchange round trip.</summary>
    /// <param name="document">The source model or absent-geometry result.</param>
    /// <returns>A production preparation whose exporter must never be invoked by admission.</returns>
    private static ModelPreviewPreparation Prepare(LegacyModelDocument? document) => new(document, 1,
        export: _ => throw new InvalidOperationException("Thumbnail admission must not invoke export."));

    /// <summary>Separates the committed ASE's two placements behind duplicate labels and an empty trailing scene.</summary>
    /// <returns>The original geometry with explicit authored scene order.</returns>
    private static LegacyModelDocument MultipleSceneFixture()
    {
        var document = Fixture();
        document.Scenes.Clear();
        foreach (var index in new[] { 0, 1 })
            document.Scenes.Add(new ModelScene { Name = "duplicate", RootNodeIndices = { index } });
        document.Scenes.Add(new ModelScene { Name = "empty" });
        return document;
    }

    /// <summary>Reads the committed geometry fixture also used by live native preview admission tests.</summary>
    /// <returns>Two disjoint authored triangle placements.</returns>
    private static LegacyModelDocument Fixture() => AseSceneBuilder.Build(AseParser.ParseFile(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase")));

    /// <summary>Builds actual application GLB output and declares independent scenes without editing binary geometry.</summary>
    /// <param name="defaultScene">The original default ordinal to exercise.</param>
    /// <returns>A self-contained GLB with two populated scenes and one empty scene.</returns>
    private static byte[] ImportedFixture(int defaultScene) => RewriteJson(GltfModelExporter.BuildGlbBytes(Fixture()).GlbBytes!, json =>
    {
        json["scenes"] = new JsonArray(
            new JsonObject { ["name"] = "duplicate", ["nodes"] = new JsonArray(JsonValue.Create(0)) },
            new JsonObject { ["name"] = "duplicate", ["nodes"] = new JsonArray(JsonValue.Create(1)) },
            new JsonObject { ["name"] = "empty" });
        json["scene"] = defaultScene;
    });

    /// <summary>Changes only GLB fixture metadata while retaining the original binary views and aligned container.</summary>
    /// <param name="bytes">Actual application writer output.</param>
    /// <param name="change">The explicit scene or unsupported-extension mutation.</param>
    /// <returns>A valid aligned container containing unchanged binary payload bytes.</returns>
    private static byte[] RewriteJson(byte[] bytes, Action<JsonObject> change)
    {
        var previousLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
        var json = JsonNode.Parse(Encoding.UTF8.GetString(bytes, 20, previousLength))!.AsObject();
        change(json);
        var encoded = Encoding.UTF8.GetBytes(json.ToJsonString());
        var alignedLength = (encoded.Length + 3) & ~3;
        var result = new byte[bytes.Length - previousLength + alignedLength];
        bytes.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)alignedLength);
        encoded.CopyTo(result.AsSpan(20));
        result.AsSpan(20 + encoded.Length, alignedLength - encoded.Length).Fill(0x20);
        bytes.AsSpan(20 + previousLength).CopyTo(result.AsSpan(20 + alignedLength));
        return result;
    }
}
