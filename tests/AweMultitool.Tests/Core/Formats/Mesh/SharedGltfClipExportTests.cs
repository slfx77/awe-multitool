using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Verifies name-based compatibility exports without conflating native clip identities.</summary>
public sealed class SharedGltfClipExportTests
{
    private static readonly string[] MergedClipNames = ["scale", "move", "last"];
    private static readonly string[] SourceClipNames = ["move", "scale", "move", "last"];
    private static readonly string[] CollidingMorphClipNames = ["scale", "move", "last", "move"];
    private static readonly string[] UniqueClipNames = ["separate", "move", "scale", "last"];
    private static readonly float[] MergedKeyTimes = [0, .5f, 1];
    private static readonly float[] FirstClipKeyTimes = [0, 1];
    private static readonly float[] SecondClipKeyTimes = [.5f, 1];

    /// <summary>Repeated skeletal names merge by exact component and time in the retained armature/SRT order.</summary>
    [Fact]
    public void DuplicateNamesPreserveLegacyKeysAndComponentOrdering()
    {
        var token = TestContext.Current.CancellationToken;
        var source = Fixture(ModelSourceKind.Granny2);
        var legacy = Export(Fixture(ModelSourceKind.Generic));
        var shared = Export(source);
        Assert.NotNull(shared.Extras?["multitoolSceneSource"]);
        Assert.Equal(MergedClipNames, shared.LogicalAnimations.Select(static clip => clip.Name));
        Assert.Equal(legacy.LogicalAnimations.Select(static clip => clip.Name), shared.LogicalAnimations.Select(static clip => clip.Name));
        var animated = shared.LogicalNodes.Single(static node => node.Name == "scale-shear");
        var originalAnimated = legacy.LogicalNodes.Single(static node => node.Name == "scale-shear");
        var actual = shared.LogicalAnimations[1].FindTranslationChannel(animated).GetTranslationSampler().GetLinearKeys().ToArray();
        var expected = legacy.LogicalAnimations[1].FindTranslationChannel(originalAnimated).GetTranslationSampler().GetLinearKeys().ToArray();
        Assert.Equal(expected, actual);
        Assert.Equal(MergedKeyTimes, actual.Select(static key => key.Key));
        Assert.Equal(new[] { Vector3.Zero, new Vector3(0, 20, 0), new Vector3(0, 30, 0) }, actual.Select(static key => key.Value));
        Assert.Equal(4, source.SkeletalAnimations.Count);
        Assert.Equal(FirstClipKeyTimes, source.SkeletalAnimations[0].Tracks[0].Times);
        Assert.Equal(SecondClipKeyTimes, source.SkeletalAnimations[2].Tracks[0].Times);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var native, out var reason, token), reason);
        Assert.NotNull(native);
        Assert.Equal(SourceClipNames, native.Animations.Select(static clip => clip.Name));
    }

    /// <summary>A colliding morph label remains a separately appended logical animation instead of merging with skeletal channels.</summary>
    [Fact]
    public void MorphCollisionPreservesIndependentAppendedClip()
    {
        var source = Fixture(ModelSourceKind.Granny2, morph: true);
        var legacy = Export(Fixture(ModelSourceKind.Generic, morph: true));
        var shared = Export(source);
        Assert.NotNull(shared.Extras?["multitoolSceneSource"]);
        Assert.Equal(CollidingMorphClipNames, shared.LogicalAnimations.Select(static clip => clip.Name));
        Assert.Equal(legacy.LogicalAnimations.Select(static clip => clip.Name), shared.LogicalAnimations.Select(static clip => clip.Name));
        Assert.All(shared.LogicalAnimations[1].Channels, static channel => Assert.NotEqual(PropertyPath.weights, channel.TargetNodePath));
        Assert.All(shared.LogicalAnimations[3].Channels, static channel => Assert.Equal(PropertyPath.weights, channel.TargetNodePath));
        Assert.Single(shared.LogicalAnimations[3].Channels);
    }

    /// <summary>Unique names retain the shared adapter's existing source order and original immutable clip objects.</summary>
    [Fact]
    public void UniqueNamesRetainExistingOrderingAndDuration()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        source.SkeletalAnimations.RemoveAt(2);
        var skeletal = Converted(source);
        var morph = new SceneAnimation("separate", [new SceneMorphTrack(2, 1, [0, 1], [0, 1])], durationSeconds: 1);
        var result = AweExportAnimationClips.Create(source, skeletal, morph, TestContext.Current.CancellationToken);
        Assert.Equal(UniqueClipNames, result.Select(static clip => clip.Name));
        Assert.Same(morph, result[0]);
        for (var index = 0; index < skeletal.Count; index++) Assert.Same(skeletal[index], result[index + 1]);
        Assert.Equal(7f, result[1].DurationSeconds);
    }

    /// <summary>Compatibility still rejects ambiguous matrix names whether the collision is skeletal or morph playback.</summary>
    /// <param name="morphCollision">Whether a generated morph clip causes the ambiguity.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MatrixNameAmbiguityRetainsFailure(bool morphCollision)
    {
        var source = Fixture(ModelSourceKind.Granny2);
        source.SkeletalAnimations.Clear();
        var matrix = new SceneAnimation("matrix", [], matrixTracks:
            [new SceneMatrixTrack(1, [0, 1], [Matrix4x4.Identity, Matrix4x4.CreateScale(2)], SceneMatrixInterpolation.NextKey)],
            durationSeconds: 1);
        var standard = new SceneAnimation("matrix", [], transformTracks:
            [new SceneTransformTrack(0, SceneTransformProperty.Translation, [0, 1], [0, 0, 0, 1, 0, 0])]);
        var morph = morphCollision ? new SceneAnimation("matrix", [new SceneMorphTrack(2, 1, [0, 1], [0, 1])]) : null;
        var failure = Assert.Throws<InvalidDataException>(() => AweExportAnimationClips.Create(source,
            morphCollision ? [matrix] : [matrix, standard], morph, TestContext.Current.CancellationToken));
        Assert.Equal("Matrix animation clip name 'matrix' is ambiguous in the document.", failure.Message);
    }

    /// <summary>The compatibility helper cannot accidentally merge native clip bases with different placement semantics.</summary>
    [Fact]
    public void NativeBasesCannotEnterCompatibilityMerge()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        var first = new SceneAnimation("same", [], transformBases: [new SceneTransformBasis(0, Matrix4x4.Identity)]);
        var second = new SceneAnimation("same", [], transformBases: [new SceneTransformBasis(0, Matrix4x4.CreateScale(2))]);
        Assert.Throws<InvalidDataException>(() => AweExportAnimationClips.Create(source, [first, second], null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation leaves original channels and clip ordering intact.</summary>
    [Fact]
    public void CancellationDoesNotModifySource()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        var clips = Converted(source);
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => AweExportAnimationClips.Create(source, clips, null, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        Assert.Equal(SourceClipNames, clips.Select(static clip => clip.Name));
        Assert.Equal(SecondClipKeyTimes, clips[2].TransformTracks[0].Times);
    }

    /// <summary>Copies standard clips through the production export key policy without applying name coalescing.</summary>
    /// <param name="source">The test document retaining independent source clips.</param>
    /// <returns>Separate immutable normalized clips in source order.</returns>
    private static List<SceneAnimation> Converted(LegacyModelDocument source) => source.SkeletalAnimations.Select(clip =>
        new SceneAnimation(clip.Name, [], transformTracks: AweExportTransformTracks.Create(clip, TestContext.Current.CancellationToken),
            durationSeconds: clip.Duration)).ToList();

    /// <summary>Reads the frozen Generic oracle or exports the current Granny fixture through production.</summary>
    /// <param name="source">The exact frozen legacy or current shared-export fixture.</param>
    /// <returns>The parsed graph, including animation order and channel keys.</returns>
    private static ModelRoot Export(LegacyModelDocument source) =>
        ModelRoot.ParseGLB(source.SourceKind == ModelSourceKind.Generic
            ? LegacyGltfBaseline.Read(source, false)
            : ExportActual(source));

    /// <summary>Encodes current output through the production writer.</summary>
    /// <param name="source">The unchanged test fixture.</param>
    /// <returns>The emitted GLB bytes.</returns>
    private static byte[] ExportActual(LegacyModelDocument source) =>
        Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(source).GlbBytes);

    /// <summary>Creates overlapping names on different nodes/components and deliberately differs source order from toolkit order.</summary>
    /// <param name="kind">Generic identifies the frozen oracle; Granny2 uses shared production admission.</param>
    /// <param name="morph">Whether to append a colliding document-wide morph clip.</param>
    /// <returns>A one-skin triangle with exact timestamps and optional independent morph animation.</returns>
    private static LegacyModelDocument Fixture(ModelSourceKind kind, bool morph = false)
    {
        var original = NativeLegacyGlbFixture.MatrixAnimation();
        var source = new LegacyModelDocument
        {
            Name = "Duplicate clips",
            SourceKind = kind,
            SourceIdentity = "fixture:duplicate-clips",
            Animation = morph ? new ModelMorphAnimation("move", [0, 1]) : null
        };
        source.Materials.AddRange(original.Materials);
        source.Meshes.AddRange(original.Meshes);
        source.Nodes.AddRange(original.Nodes);
        source.Nodes[1] = new ModelNode { Name = "scale-shear", LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One) };
        source.Skins.AddRange(original.Skins);
        source.Scenes.AddRange(original.Scenes);
        var first = new ModelSkeletalAnimation { Name = "move", Duration = 7 };
        first.Tracks.Add(new ModelBoneTrack(1, [0, 1], [Vector3.Zero, new Vector3(0, 10, 0)], null, null));
        var scale = new ModelSkeletalAnimation { Name = "scale", Duration = 1 };
        scale.Tracks.Add(new ModelBoneTrack(0, [0, 1], null, null, [Vector3.One, new Vector3(2)]));
        var second = new ModelSkeletalAnimation { Name = "move", Duration = 9 };
        second.Tracks.Add(new ModelBoneTrack(1, [.5f, 1], [new Vector3(0, 20, 0), new Vector3(0, 30, 0)], null, null));
        second.Tracks.Add(new ModelBoneTrack(0, [0, 1], null, [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)], null));
        var last = new ModelSkeletalAnimation { Name = "last", Duration = 1 };
        last.Tracks.Add(new ModelBoneTrack(0, [0, 1], [Vector3.Zero, Vector3.UnitX], null, null));
        source.SkeletalAnimations.AddRange([first, scale, second, last]);
        if (morph)
        {
            var primitive = source.Meshes[0].Primitives[0];
            var morphMesh = new ModelMesh { Name = "morph triangle" };
            morphMesh.Primitives.Add(new ModelPrimitive
            {
                Name = primitive.Name,
                MaterialIndex = primitive.MaterialIndex,
                Vertices = primitive.Vertices,
                Indices = primitive.Indices,
                MorphTargets = [Enumerable.Repeat(Vector3.UnitY, primitive.Vertices.Length).ToArray()]
            });
            source.Meshes.Add(morphMesh);
            source.Nodes.Add(new ModelNode { Name = "morph node", MeshIndex = 1 });
            source.Scenes[0].RootNodeIndices.Add(3);
        }
        source.RecomputeTriangleCount();
        return source;
    }
}
