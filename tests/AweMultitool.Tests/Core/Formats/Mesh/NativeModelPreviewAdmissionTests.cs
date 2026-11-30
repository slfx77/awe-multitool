using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Tests the actual ASE parser/builder/adapter boundary, without asserting native visual parity.</summary>
public sealed class NativeModelPreviewAdmissionTests
{
    /// <summary>The committed fixture retains duplicate placement names and exact Y-up geometry without GLB serialization.</summary>
    [Fact]
    public void RealAseFixtureRetainsGeometryAndDistinctPlacements()
    {
        var document = Fixture();
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, TestContext.Current.CancellationToken), reason);
        Assert.Equal(2, scene.Nodes.Count);
        Assert.Equal(scene.Nodes[0].Name, scene.Nodes[1].Name);
        Assert.Equal(2, scene.Scenes[0].RootNodeIndices.Count);
        Assert.NotEqual(scene.Nodes[0].MeshIndex, scene.Nodes[1].MeshIndex);
        Assert.All(scene.Materials, static material => Assert.True(material.Unlit));
        Assert.All(scene.Materials, static material => Assert.Equal(SceneAlphaMode.Opaque, material.AlphaMode));
        Assert.Empty(scene.Animations);
        Assert.Equal(document.SourceIdentity, scene.SourceIdentity);
        var bounds = NativeModelPreviewAdmission.Measure(scene, TestContext.Current.CancellationToken);
        Assert.Equal(new Vector3(-3, -1, 0), bounds.Minimum);
        Assert.Equal(new Vector3(3, 1, 0), bounds.Maximum);
    }

    /// <summary>Explicit scene selection frames only its roots and leaves the immutable nonzero default unchanged.</summary>
    [Fact]
    public void RequestedSceneBoundsExcludeOtherPlacementsAndRejectEmptyRoots()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelPreviewAdmission.TryAdapt(Fixture(), out var source, out var reason, token), reason);
        var scene = new ModelDocument(source.SourceFormat, source.Name,
            [new SceneDefinition("duplicate", [0]), new SceneDefinition("duplicate", [1]), new SceneDefinition("empty", [])],
            source.Nodes, source.Meshes, source.Materials, source.Images, source.Samplers, source.Animations,
            defaultSceneIndex: 1, sourceIdentity: source.SourceIdentity, skins: source.Skins);

        var left = NativeModelPreviewAdmission.Measure(scene, 0, token);
        Assert.Equal(new Vector3(-3, -1, 0), left.Minimum);
        Assert.Equal(new Vector3(-1, 1, 0), left.Maximum);
        var right = NativeModelPreviewAdmission.Measure(scene, 1, token);
        Assert.Equal(new Vector3(1, -1, 0), right.Minimum);
        Assert.Equal(new Vector3(3, 1, 0), right.Maximum);
        Assert.Equal(right.Minimum, NativeModelPreviewAdmission.Measure(scene, token).Minimum);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, 0, false, out var admittedLeft, out reason, token), reason);
        Assert.Equal(new Vector3(-3, -1, 0), admittedLeft.Minimum);
        Assert.Equal(new Vector3(-1, 1, 0), admittedLeft.Maximum);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, 1, false, out var admittedRight, out reason, token), reason);
        Assert.Equal(new Vector3(1, -1, 0), admittedRight.Minimum);
        Assert.Equal(new Vector3(3, 1, 0), admittedRight.Maximum);
        Assert.False(NativeGlbAdmission.TryAdmit(scene, 2, false, out var refusedBounds, out reason, token));
        Assert.Null(refusedBounds);
        Assert.Contains("geometry", reason, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => NativeModelPreviewAdmission.Measure(scene, 2, token));
        foreach (var invalidIndex in new[] { -1, scene.Scenes.Count })
        {
            Assert.False(NativeGlbAdmission.TryAdmit(scene, invalidIndex, false, out refusedBounds, out reason, token));
            Assert.Null(refusedBounds);
            Assert.Contains("scene index", reason, StringComparison.Ordinal);
            var failure = Assert.Throws<ArgumentOutOfRangeException>(() => NativeModelPreviewAdmission.Measure(scene, invalidIndex, token));
            Assert.Equal("sceneIndex", failure.ParamName);
        }
        var canceled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => NativeGlbAdmission.TryAdmit(scene, 0, false, out _, canceled));
        Assert.Throws<OperationCanceledException>(() => NativeGlbAdmission.TryAdmit(scene, 0, false, out _, out _, canceled));
        Assert.Throws<OperationCanceledException>(() => NativeModelPreviewAdmission.Measure(scene, 0, canceled));
        Assert.Equal(1, scene.DefaultSceneIndex);
    }

    /// <summary>Explicit opt-in preserves every scene and owned buffer while later selections reuse the same conversion.</summary>
    [Fact]
    public void ExplicitSceneAdmissionRetainsEmptyDefaultAndDuplicateSceneIdentities()
    {
        var document = MultipleSceneFixture();
        var token = TestContext.Current.CancellationToken;
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var legacy, out var reason, token));
        Assert.Null(legacy);
        Assert.Contains("Multiple scene", reason, StringComparison.Ordinal);
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, 0, out var empty, out reason, token));
        Assert.Null(empty);
        Assert.Contains("geometry", reason, StringComparison.Ordinal);

        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, 1, out var scene, out reason, token), reason);
        Assert.Equal(3, scene.Scenes.Count);
        Assert.Empty(scene.Scenes[0].RootNodeIndices);
        Assert.Equal(scene.Scenes[1].Name, scene.Scenes[2].Name);
        Assert.Equal(0, Assert.Single(scene.Scenes[1].RootNodeIndices));
        Assert.Equal(1, Assert.Single(scene.Scenes[2].RootNodeIndices));
        Assert.Equal(0, scene.DefaultSceneIndex);
        var left = NativeModelPreviewAdmission.Measure(scene, 1, token);
        Assert.Equal(new Vector3(-3, -1, 0), left.Minimum);
        Assert.Equal(new Vector3(-1, 1, 0), left.Maximum);
        var right = NativeModelPreviewAdmission.Measure(scene, 2, token);
        Assert.Equal(new Vector3(1, -1, 0), right.Minimum);
        Assert.Equal(new Vector3(3, 1, 0), right.Maximum);

        var original = scene.Meshes[1].Primitives[0].Vertices[0].Position;
        document.Meshes[1].Primitives[0].Vertices[0] = new ModelVertex(new Vector3(999), Vector3.UnitZ, Vector4.One, Vector2.Zero);
        document.Scenes[2].RootNodeIndices.Clear();
        Assert.Equal(original, scene.Meshes[1].Primitives[0].Vertices[0].Position);
        Assert.Equal(1, Assert.Single(scene.Scenes[2].RootNodeIndices));
        Assert.Equal(right.Maximum, NativeModelPreviewAdmission.Measure(scene, 2, token).Maximum);
    }

    /// <summary>Invalid ordinals fail without publishing a document and cancellation takes precedence over selection checks.</summary>
    [Fact]
    public void ExplicitSceneAdmissionRejectsInvalidSelectionAndCancellation()
    {
        var document = MultipleSceneFixture();
        foreach (var index in new[] { -1, document.Scenes.Count })
        {
            Assert.False(NativeModelPreviewAdmission.TryAdapt(document, index, out var scene, out var reason,
                TestContext.Current.CancellationToken));
            Assert.Null(scene);
            Assert.Contains("scene index", reason, StringComparison.Ordinal);
        }
        var canceled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => NativeModelPreviewAdmission.TryAdapt(document, 1, out _, out _, canceled));
        Assert.Throws<OperationCanceledException>(() => NativeModelPreviewAdmission.TryAdapt(document, -1, out _, out _, canceled));
    }

    /// <summary>Choosing an eligible scene cannot bypass an unsupported material elsewhere in the retained source.</summary>
    [Fact]
    public void ExplicitSceneAdmissionPreservesWholeDocumentPolicy()
    {
        var document = MultipleSceneFixture();
        document.Materials.Add(new RenderMaterial { Name = "unselected lit material", Unlit = false });
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, 1, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.Contains("unlit", reason, StringComparison.Ordinal);
    }

    /// <summary>Supported alpha modes retain coverage, cutoff and face policy without flattening either placement.</summary>
    [Theory]
    [InlineData(ModelAlphaMode.Opaque, SceneAlphaMode.Opaque)]
    [InlineData(ModelAlphaMode.Mask, SceneAlphaMode.Mask)]
    [InlineData(ModelAlphaMode.Blend, SceneAlphaMode.Blend)]
    [InlineData(ModelAlphaMode.Add, SceneAlphaMode.Additive)]
    public void SupportedAlphaModesRetainAuthoredMaterial(ModelAlphaMode sourceMode, SceneAlphaMode expectedMode)
    {
        var document = Fixture();
        var authored = document.Materials[0];
        authored.AlphaMode = sourceMode;
        authored.AlphaCutoff = 0.25f;
        authored.BaseColor = new Vector4(0.8f, 0.4f, 0.2f, 0.375f);
        authored.DoubleSided = true;

        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var material = Assert.Single(scene.Materials);
        Assert.Equal(expectedMode, material.AlphaMode);
        Assert.Equal(0.25f, material.AlphaCutoff);
        Assert.Equal(authored.BaseColor, material.BaseColor);
        Assert.True(material.DoubleSided);
        Assert.True(material.Unlit);
        Assert.Equal(2, scene.Nodes.Count);
        Assert.All(scene.Meshes, static mesh => Assert.Equal(0, Assert.Single(mesh.Primitives).MaterialIndex));

        authored.AlphaMode = ModelAlphaMode.Add;
        authored.BaseColor = Vector4.Zero;
        Assert.Equal(expectedMode, material.AlphaMode);
        Assert.Equal(0.375f, material.BaseColor.W);
    }

    /// <summary>Policies requiring additional renderer or application parity remain explicit fallback decisions.</summary>
    [Theory]
    [InlineData("lit")]
    [InlineData("unknown-alpha")]
    [InlineData("animation")]
    [InlineData("morph")]
    [InlineData("skeletal")]
    [InlineData("active-skin")]
    [InlineData("multiple-scenes")]
    [InlineData("missing-material")]
    [InlineData("missing-image")]
    [InlineData("flipbook")]
    public void UnsupportedContentIsNotSilentlySimplified(string capability)
    {
        var document = Fixture();
        switch (capability)
        {
            case "lit": document.Materials[0].Unlit = false; break;
            case "unknown-alpha": document.Materials[0].AlphaMode = (ModelAlphaMode)99; break;
            case "animation": document.Animation = new ModelMorphAnimation("clip", [0, 1]); break;
            case "skeletal": document.SkeletalAnimations.Add(new ModelSkeletalAnimation { Name = "clip" }); break;
            case "active-skin":
                var node = document.Nodes[0];
                document.Nodes[0] = new ModelNode { Name = node.Name, MeshIndex = node.MeshIndex, SkinIndex = 0 };
                break;
            case "morph":
                var primitive = document.Meshes[0].Primitives[0];
                document.Meshes[0].Primitives[0] = new ModelPrimitive
                {
                    Name = primitive.Name,
                    MaterialIndex = primitive.MaterialIndex,
                    Vertices = primitive.Vertices,
                    Indices = primitive.Indices,
                    MorphTargets = [new Vector3[primitive.Vertices.Length]]
                };
                break;
            case "multiple-scenes": document.Scenes.Add(new ModelScene { Name = "other" }); break;
            case "missing-material": document.Materials.Clear(); break;
            case "missing-image": document.Materials[0].TextureIndex = 12; break;
            case "flipbook":
                document.Nodes.Add(new ModelNode { Name = "extension", Flipbook = new ModelFlipbook(1, 0, 2, 100) });
                document.Scenes[0].RootNodeIndices.Add(document.Nodes.Count - 1);
                break;
        }
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Even unsupported data observes cancellation before producing an admission result.</summary>
    [Fact]
    public void CanceledAdmissionDoesNotPublishAReplacement()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => NativeModelPreviewAdmission.TryAdapt(
            new LegacyModelDocument { Name = "other-format" }, out _, out _, cancellation.Token));
    }

    /// <summary>The native input owns its position arrays after the game-side result changes.</summary>
    [Fact]
    public void AdaptedGeometryDoesNotBorrowMutableBuilderBuffers()
    {
        var document = Fixture();
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out _, TestContext.Current.CancellationToken));
        var original = scene.Meshes[0].Primitives[0].Vertices[0].Position;
        document.Meshes[0].Primitives[0].Vertices[0] = new ModelVertex(new Vector3(999), Vector3.UnitZ, Vector4.One, Vector2.Zero);
        Assert.Equal(original, scene.Meshes[0].Primitives[0].Vertices[0].Position);
    }

    /// <summary>Initial framing contains every indexed fixture vertex at actual wide, square, and narrow aspects.</summary>
    [Theory]
    [InlineData(0.35f)]
    [InlineData(1f)]
    [InlineData(2.5f)]
    public void SharedFramingContainsTheActualFixture(float aspect)
    {
        Assert.True(NativeModelPreviewAdmission.TryAdapt(Fixture(), out var scene, out _, TestContext.Current.CancellationToken));
        var bounds = NativeModelPreviewAdmission.Measure(scene, TestContext.Current.CancellationToken);
        var camera = NativeModelPreviewAdmission.Frame(bounds, aspect);
        var frame = camera.CreateFrame(aspect, 1);
        foreach (var vertex in scene.Meshes.SelectMany(static mesh => mesh.Primitives).SelectMany(static primitive => primitive.Vertices))
        {
            var clip = Vector4.Transform(new Vector4(vertex.Position, 1), frame.ViewProjection);
            Assert.True(clip.W > 0);
            Assert.InRange(clip.X / clip.W, -1f, 1f);
            Assert.InRange(clip.Y / clip.W, -1f, 1f);
            Assert.InRange(clip.Z / clip.W, 0f, 1f);
        }
        var moved = CameraNavigation.Dolly(camera, 0.8);
        Assert.Same(camera.Lens, moved.Lens);
        Assert.Equal(camera.Pivot, moved.Pivot);
        Assert.True(moved.Distance < camera.Distance);
    }

    /// <summary>Separates the real fixture's disjoint placements behind duplicate scene labels and an empty default.</summary>
    /// <returns>An unchanged geometry source with three original scene ordinals.</returns>
    private static LegacyModelDocument MultipleSceneFixture()
    {
        var document = Fixture();
        document.Scenes.Clear();
        document.Scenes.Add(new ModelScene { Name = "empty" });
        foreach (var index in new[] { 0, 1 })
        {
            var definition = new ModelScene { Name = "duplicate" };
            definition.RootNodeIndices.Add(index);
            document.Scenes.Add(definition);
        }
        return document;
    }

    /// <summary>Reads the same committed file accepted by the interactive --viewer-parity route.</summary>
    private static LegacyModelDocument Fixture() => AseSceneBuilder.Build(AseParser.ParseFile(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase")));
}
