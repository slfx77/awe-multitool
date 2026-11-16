// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Prevents an authored but undecodable Granny 2 texture from becoming a successful white prepared material.</summary>
public sealed class Gr2UnresolvedMaterialPreparationTests
{
    /// <summary>Unsupported subformats and absent encoded payload keep material/texture identity without becoming inspection mode.</summary>
    /// <param name="emptyPayload">Whether the authored mip contains no encoded bytes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredUnresolvedTextureKeepsExactSlotAndPurpose(bool emptyPayload)
    {
        var tree = Gr2ModelAppearanceBuilderTests.TexturedModel(3, emptyPayload ? [] : [0xfe], subFormat: 8);
        var token = TestContext.Current.CancellationToken;
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "model",
            sourceIdentity: "fixture:actor/entry-9", cancellationToken: token));

        Assert.False(parts.IsInspection);
        Assert.Null(parts.SourceImages);
        Assert.Null(parts.SourceMaterials);
        Assert.Empty(parts.Textures);
        var unresolved = Assert.Single(parts.UnresolvedMaterials);
        Assert.Equal(0, unresolved.Key);
        Assert.Equal(parts.Materials[unresolved.Key].Name, unresolved.Value.Name);
        var requirement = unresolved.Value.Source!.RequiredPreparation!;
        Assert.Equal("awt.gr2.material-preparation", requirement.Code);
        Assert.Contains("material section 0 offset 6080", requirement.Reason, StringComparison.Ordinal);
        Assert.Contains("texture section 1 offset 1024", requirement.Reason, StringComparison.Ordinal);
        Assert.Contains("encoding 3, subformat 8", requirement.Reason, StringComparison.Ordinal);
        Assert.Equal("fixture:actor/entry-9", parts.SourceIdentity);
        Assert.NotNull(parts.ToLegacyDocument(token));

        var scene = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(tree, "model",
            sourceIdentity: parts.SourceIdentity, cancellationToken: token));
        SceneValidation.ValidateStructure(scene, token);
        Assert.Equal(parts.SourceIdentity, scene.SourceIdentity);
        Assert.Equal(requirement.Reason, Assert.Single(scene.Materials).Source!.RequiredPreparation!.Reason);
        Assert.Throws<NotSupportedException>(() => SceneValidation.RequirePreparedMaterials(scene, token));
    }

    /// <summary>A missing payload in a known encoding remains malformed instead of being accepted or downgraded to plain white.</summary>
    [Fact]
    public void SupportedEncodingWithMissingPixelsStillFails()
    {
        var tree = Gr2ModelAppearanceBuilderTests.TexturedModel(1, []);
        Assert.Throws<InvalidDataException>(() => Gr2ModelBuilder.PrepareModel(tree, "model",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>A genuinely untextured source remains prepared and carries no false texture requirement.</summary>
    [Fact]
    public void NoAuthoredTextureRemainsPrepared()
    {
        var tree = Gr2BindShearFixture.Create(true, Matrix4x4.Identity);
        var token = TestContext.Current.CancellationToken;
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(tree, "model", cancellationToken: token));
        Assert.Empty(parts.UnresolvedMaterials);
        var scene = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(tree, "model", cancellationToken: token));
        Assert.All(scene.Materials, material => Assert.Null(material.Source?.RequiredPreparation));
        SceneValidation.RequirePreparedMaterials(scene, token);
        SceneValidation.ValidateStructure(scene, token);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.NotNull(primitive.SkinInfluences?.Granny2FourWeightBytes);
        // Prepared materials do not lower the source-declared SSE skin arithmetic for a legacy consumer.
        var legacyFailure = Assert.Throws<InvalidDataException>(() => SceneValidation.Validate(scene, token));
        Assert.Contains("Granny 2 four-weight SSE skin arithmetic", legacyFailure.Message, StringComparison.Ordinal);
    }

    /// <summary>Owned conversion overrides cannot alias a mutable caller map or substitute another material slot or label.</summary>
    [Fact]
    public void OverridesAreImmutableAndValidateIdentity()
    {
        var parts = Assert.IsType<Gr2PreparedModel>(Gr2ModelBuilder.PrepareModel(
            Gr2ModelAppearanceBuilderTests.TexturedModel(3, subFormat: 8), "model", cancellationToken: TestContext.Current.CancellationToken));
        var material = Assert.Single(parts.UnresolvedMaterials).Value;
        var supplied = new Dictionary<int, SceneMaterial> { [0] = material };
        var captured = Copy(parts, supplied);
        supplied.Clear();
        Assert.Same(material, Assert.Single(captured.UnresolvedMaterials).Value);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<int, SceneMaterial>)captured.UnresolvedMaterials).Clear());
        Assert.Throws<ArgumentException>(() => Copy(parts, new Dictionary<int, SceneMaterial> { [-1] = material }));
        Assert.Throws<ArgumentException>(() => Copy(parts, new Dictionary<int, SceneMaterial> { [parts.Materials.Count] = material }));
        Assert.Throws<ArgumentException>(() => Copy(parts, new Dictionary<int, SceneMaterial> { [0] = material, [1] = material }));
        Assert.Throws<ArgumentException>(() => Copy(parts, new Dictionary<int, SceneMaterial>
            { [0] = new SceneMaterial(material.Name, Vector4.One) }));
        Assert.Throws<ArgumentException>(() => Copy(parts, new Dictionary<int, SceneMaterial>
            { [0] = Gr2MaterialInspection.UnresolvedMaterial("another material", "Unresolved texture.") }));
    }

    /// <summary>Source-scene preparation keeps lazy browser compatibility while rejecting file output and unchanged ordinary admission.</summary>
    [Fact]
    public void SourceSceneRetainsOnlyExplicitCompatibilityOutput()
    {
        var token = TestContext.Current.CancellationToken;
        var scene = Assert.IsType<ModelDocument>(Gr2ModelAppearanceBuilder.Build(
            Gr2ModelAppearanceBuilderTests.TexturedModel(3, subFormat: 8), "model", cancellationToken: token));
        var calls = 0;
        var browser = new byte[] { 7, 8, 9 };
        var prepared = ModelPreviewPreparation.FromSourceScene(scene, 1, _ => { calls++; return (browser, 1); }, token);
        Assert.Same(scene, prepared.SharedScene);
        Assert.Null(prepared.Document);
        Assert.Equal(0, calls);
        Assert.False(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnailScene, out _, out var reason, token));
        Assert.Null(thumbnailScene);
        Assert.Contains("awt.gr2.material-preparation", reason!, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromScene(scene, 1, token));
        Assert.Throws<OperationCanceledException>(() => ModelPreviewPreparation.FromSourceScene(scene, 1,
            _ => { calls++; return (browser, 1); }, new CancellationToken(canceled: true)));
        Assert.Contains("awt.gr2.material-preparation", Assert.Throws<NotSupportedException>(
            () => prepared.GetExportGlb(token)).Message, StringComparison.Ordinal);
        Assert.Equal(0, calls);
        Assert.Same(browser, prepared.GetGlb(token).Glb);
        Assert.Same(browser, prepared.GetGlb(token).Glb);
        Assert.Equal(1, calls);
        Assert.Throws<NotSupportedException>(() => prepared.GetExportGlb(token));
        Assert.Equal(1, calls);
    }

    /// <summary>The actual original reader retains source and animation identity while executable fidelity reports explicit writer rejection.</summary>
    /// <returns>Completion after the bounded fixture read and normal source/cache retirement.</returns>
    [Fact]
    public async Task OriginalReaderRejectsUnresolvedFidelityWithoutLosingAnimation()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = GrannyModelSourceFixture.Encode(Gr2ModelAppearanceBuilderTests.TexturedModel(3, [], subFormat: 8));
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/actor.gr2", bytes, "model-entry-9"));
        var animation = source.Add("clips/idle.gr2", Gr2RootPlacementFixture.Create(), "clip-entry-7");
        var input = ModelInputItem.File(item, Path.Combine(Path.GetTempPath(), "unresolved-actor.gr2"));
        var request = ModelWorkflow.CreateFidelityRequest(input, new ModelConvertOptions("glb"), .01,
            readerOptions: new Dictionary<string, string>
            {
                [GrannyModelSourceOptions.AnimationSourceOption] = "clips/idle.gr2",
                [GrannyModelSourceOptions.AnimationOccurrenceOption] = animation.Reference.OccurrenceId!
            }, cancellationToken: token);
        // Only this bounded synthetic triangle is admitted; production estimates and limits remain unchanged.
        var operation = new ModelInfoOperation(ModelWorkflow.CreateReaders(), ModelWorkflow.CreateWriters(),
            new ModelMemoryGate(() => new ModelMemorySample(64L * 1024 * 1024 * 1024)));

        var result = await operation.ExecuteAsync(request, token);

        Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
        Assert.Equal(1, result.ExitCode);
        Assert.Equal(item.Reference, result.Reference);
        Assert.NotNull(result.Document);
        Assert.Equal(item.Reference.ToString(), result.Document.SourceIdentity);
        Assert.Equal(1, result.Document.NumAnimations);
        Assert.Equal(1, result.Document.Faces);
        Assert.Equal("awt.gr2.material-preparation", Assert.Single(result.Document.MaterialPreparationRequirements).Requirement.Code);
        Assert.Contains("awt.gr2.material-preparation", Assert.Single(result.Writers).Failure!, StringComparison.Ordinal);
        Assert.Contains(animation.Reference, source.Opened);
        Assert.False(source.Disposed);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
    }

    /// <summary>Reuses an owned preparation's domains while supplying one caller-owned override map to its validating constructor.</summary>
    /// <param name="source">Existing owned geometry, material and animation domains.</param>
    /// <param name="overrides">Caller-owned conversion material overrides.</param>
    /// <returns>A new preparation with a separately captured override map.</returns>
    private static Gr2PreparedModel Copy(Gr2PreparedModel source, IReadOnlyDictionary<int, SceneMaterial> overrides) =>
        new(source.Name, source.SourceIdentity, source.AnimationSourceIdentity, source.Nodes, source.Skins, source.Meshes,
            source.Materials, source.Textures, source.Scenes, source.SkeletalAnimations, source.ExtrasJson,
            source.Diagnostics, source.RequiresLegacyBindExport, source.NativePreviewLimitations,
            unresolvedMaterials: overrides);
}
