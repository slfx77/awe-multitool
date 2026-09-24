using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact GR2 root placement through reflected readers, native sampling and generated file import.</summary>
public sealed class Gr2RootPlacementTests
{
    private static readonly Matrix4x4 Shear = new(1, 2, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    private static readonly Matrix4x4 InverseShear = new(1, -2, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    private static readonly Matrix4x4 SingularPlacement = new(1, 2, 0, 0, .5f, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    private static readonly float[] SourceTimes = [0, 2];
    private static readonly Vector3[] SourceTranslations = [Vector3.Zero, new(4, 0, 0)];
    private static readonly Vector3[] PlainRest = [Vector3.Zero, Vector3.UnitX, -Vector3.UnitZ];
    private static readonly Vector3[] ShearedRest = [Vector3.Zero, new(1, 0, -2), -Vector3.UnitZ];

    /// <summary>Root rotation remains spherical between source samples while exact placement and inverse binds cancel in clip space.</summary>
    /// <param name="skinned">Whether vertices use the skin palette or a rigid inverse-bind child node.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShearedModelPlacementRetainsRawRootCurvesAndExactGeneratedFile(bool skinned)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = Build(Gr2BindShearFixture.Create(skinned, InverseShear, modelPlacement: Shear),
            Gr2RootPlacementFixture.Create());
        var clip = Assert.Single(source.SkeletalAnimations);
        var track = Assert.Single(clip.Tracks);
        var basis = Assert.Single(clip.TransformBases);
        Assert.Equal(track.NodeIndex, basis.NodeIndex);
        Assert.Equal(InverseShear, basis.PostTransform);
        Assert.Equal(SourceTimes, track.Times);
        Assert.Equal(SourceTranslations, track.Translations);
        var rotations = Assert.IsAssignableFrom<IReadOnlyList<Quaternion>>(track.Rotations);
        Assert.Equal(Quaternion.Identity, rotations[0]);
        Assert.True(MathF.Abs(rotations[1].Z - MathF.Sqrt(.5f)) < .00001f);
        Assert.True(MathF.Abs(rotations[1].W - MathF.Sqrt(.5f)) < .00001f);
        Assert.Empty(clip.MatrixTracks);
        Assert.Empty(source.NativePreviewLimitations);
        var placement = Assert.Single(source.Nodes, static node => node.Name == "bind-shear");
        Assert.Equal(Shear, placement.Transform);
        Assert.Equal(Matrix4x4.Identity, placement.LegacyExportTransform);
        var originalMatrices = source.Nodes.Select(static node => node.Transform).ToArray();
        var originalRotations = rotations.ToArray();
        var native = Native(source);
        AssertPose(native, null, ShearedRest);
        AssertPose(native, .5f, RootPose());
        var exact = Generated(source);
        AssertPose(exact, null, ShearedRest);
        AssertPose(exact, .5f, RootPose());
        Assert.Equal(InverseShear, Assert.Single(Assert.Single(exact.Animations).TransformBases).PostTransform);

        var browser = Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(source).GlbBytes);
        var saved = GltfModelExporter.Save(source, output.Root, "root-placement-legacy", token);
        var file = await File.ReadAllBytesAsync(Assert.IsType<string>(saved.OutputPath), token);
        foreach (var bytes in new[] { browser, file })
        {
            var graph = ModelRoot.ParseGLB(bytes);
            Assert.Null(graph.Extras?["multitoolTransformBases"]);
            Assert.NotNull(graph.Extras?["aweGrannyPlacementCompatibility"]);
            var legacy = Reopen(source, bytes);
            AssertPose(legacy, null, PlainRest);
            AssertPose(legacy, .5f, RootPose());
        }
        Assert.Equal(originalMatrices, source.Nodes.Select(static node => node.Transform));
        Assert.Equal(originalRotations, track.Rotations);
        Assert.Equal(SourceTranslations, track.Translations);
        Assert.Equal(InverseShear, basis.PostTransform);
    }

    /// <summary>A nonrigid group correction remains playable natively while browser and CLI retain their historical explicit failure.</summary>
    [Fact]
    public void NonrigidGroupPlacementPreservesNativeAnimationAndHistoricalExportError()
    {
        using var output = new ModelExportTestDirectory();
        var source = Build(Gr2BindShearFixture.Create(skinned: true, InverseShear),
            Gr2RootPlacementFixture.Create(groupPlacement: Shear));
        var clip = Assert.Single(source.SkeletalAnimations);
        Assert.Equal(Shear, Assert.Single(clip.TransformBases).PostTransform);
        Assert.Contains("root placement is not a finite rigid transform", clip.LegacyExportError!, StringComparison.Ordinal);
        Assert.Empty(source.NativePreviewLimitations);
        AssertPose(Native(source), .5f, RootPose(xIntoY: 2));
        AssertPose(Generated(source), .5f, RootPose(xIntoY: 2));

        AssertHistoricalError(source, output.Root, "root placement is not a finite rigid transform");
        AssertPose(Native(source), .5f, RootPose(xIntoY: 2));
    }

    /// <summary>An authored empty root record owns a constant correction; a root absent from the clip remains at its bind placement.</summary>
    [Fact]
    public void EmptyRootTrackAppliesBasisButAbsentRootTrackKeepsPlacement()
    {
        var model = Gr2BindShearFixture.Create(skinned: true, InverseShear, modelPlacement: Shear);
        var empty = Build(model, Gr2RootPlacementFixture.Create(emptyRootTrack: true));
        var clip = Assert.Single(empty.SkeletalAnimations);
        Assert.Empty(clip.Tracks);
        Assert.Empty(clip.MatrixTracks);
        Assert.Equal(InverseShear, Assert.Single(clip.TransformBases).PostTransform);
        AssertPose(Native(empty), null, ShearedRest);
        AssertPose(Native(empty), .5f, PlainRest);
        var exact = Generated(empty);
        Assert.Empty(Assert.Single(exact.Animations).TransformTracks);
        AssertPose(exact, .5f, PlainRest);
        var projected = Reopen(empty, Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(empty).GlbBytes));
        Assert.Empty(projected.Animations);
        AssertPose(projected, null, PlainRest);

        var absent = Build(model, Gr2MultiClipFixture.Create());
        Assert.All(absent.SkeletalAnimations, static animation => Assert.Empty(animation.TransformBases));
        // The child moves ten units in X; its bind shear and model shear each add twenty units in Y.
        Vector3[] expected = [new(10, 0, -40), new(11, 0, -42), new(10, 0, -41)];
        AssertPose(Native(absent), .5f, expected);
        AssertPose(Generated(absent), .5f, expected);
    }

    /// <summary>Inactive scale/shear fields on model and group placement do not become an implicit correction.</summary>
    [Fact]
    public void PlacementFlagsSuppressInactiveShearForModelAndTrackGroup()
    {
        var source = Build(Gr2BindShearFixture.Create(skinned: true, InverseShear,
            modelPlacement: Shear, placementFlags: 0),
            Gr2RootPlacementFixture.Create(groupPlacement: Shear, placementFlags: 0));
        var placement = Assert.Single(source.Nodes, static node => node.Name == "bind-shear");
        Assert.Equal(Matrix4x4.Identity, placement.Transform);
        Assert.Null(placement.LegacyExportTransform);
        Assert.Empty(Assert.Single(source.SkeletalAnimations).TransformBases);
        Assert.Empty(source.NativePreviewLimitations);

        AssertPose(Native(source), .5f, RootPose());
        AssertPose(Generated(source), .5f, RootPose());
    }

    /// <summary>Exactly equal singular placements require no inverse and retain the original affine world deformation.</summary>
    [Fact]
    public void EqualSingularPlacementsUseIdentityCorrectionWithoutRejectingNative()
    {
        using var output = new ModelExportTestDirectory();
        var source = Build(Gr2BindShearFixture.Create(skinned: true, InverseShear, modelPlacement: SingularPlacement),
            Gr2RootPlacementFixture.Create(groupPlacement: SingularPlacement));
        Assert.Equal(Matrix4x4.Identity, Assert.Single(Assert.Single(source.SkeletalAnimations).TransformBases).PostTransform);
        Assert.Empty(source.NativePreviewLimitations);
        Assert.False(source.RequiresLegacyBindExport);
        Assert.Equal(SingularPlacement, Assert.Single(source.Nodes, static node => node.Name == "bind-shear").Transform);

        AssertPose(Native(source), .5f, RootPose(xIntoY: 2, yIntoX: .5f));
        AssertPose(Generated(source), .5f, RootPose(xIntoY: 2, yIntoX: .5f));
        AssertHistoricalError(source, output.Root, "root placement is not a finite rigid transform");
    }

    /// <summary>Separate source records for root position and orientation share one correction after both are sampled.</summary>
    [Fact]
    public void SplitRootComponentRecordsShareOneBasisAndRetainBetweenKeyRotation()
    {
        var source = Build(Gr2BindShearFixture.Create(skinned: true, InverseShear, modelPlacement: Shear),
            Gr2RootPlacementFixture.Create(splitRootTracks: true));
        var clip = Assert.Single(source.SkeletalAnimations);
        Assert.Equal(2, clip.Tracks.Count);
        var translation = Assert.Single(clip.Tracks, static track => track.Translations is not null);
        var rotation = Assert.Single(clip.Tracks, static track => track.Rotations is not null);
        Assert.Null(translation.Rotations);
        Assert.Null(rotation.Translations);
        Assert.Equal(translation.NodeIndex, rotation.NodeIndex);
        Assert.Equal(translation.NodeIndex, Assert.Single(clip.TransformBases).NodeIndex);
        Assert.Null(clip.LegacyExportError);

        AssertPose(Native(source), .5f, RootPose());
        AssertPose(Generated(source), .5f, RootPose());
        AssertPose(Reopen(source, Assert.IsType<byte[]>(GltfModelExporter.BuildGlbBytes(source).GlbBytes)), .5f, RootPose());
    }

    /// <summary>A disconnected skeleton keeps both roots without declaring one as every joint's ancestor.</summary>
    [Fact]
    public void MultipleRootsDoNotInventASkeletonAncestorOrCorrectAnUntrackedRoot()
    {
        var source = Build(Gr2BindShearFixture.Create(skinned: true, InverseShear,
            modelPlacement: Shear, multipleRoots: true), Gr2RootPlacementFixture.Create());
        Assert.Null(Assert.Single(source.Skins).SkeletonRootNodeIndex);
        var clip = Assert.Single(source.SkeletalAnimations);
        Assert.Equal(Assert.Single(clip.Tracks).NodeIndex, Assert.Single(clip.TransformBases).NodeIndex);
        var native = Native(source);
        Assert.Null(Assert.Single(native.Skins).SkeletonRootNodeIndex);
        AssertPose(native, .5f, ShearedRest);
        var exact = Generated(source);
        Assert.Null(Assert.Single(exact.Skins).SkeletonRootNodeIndex);
        AssertPose(exact, .5f, ShearedRest);
    }

    /// <summary>Runs both production reflected readers with an independently serialized animation input.</summary>
    /// <param name="model">The owned reflected model tree.</param>
    /// <param name="animationBytes">Fixture-owned serialized GR2 animation bytes.</param>
    /// <returns>The completed application model.</returns>
    private static LegacyModelDocument Build(Gr2TypeTree model, byte[] animationBytes)
    {
        var animation = Gr2TypeTree.Parse(Gr2Container.Parse(animationBytes, "root-placement.gr2"));
        return Assert.IsType<LegacyModelDocument>(Gr2ModelBuilder.Build(model, animation, "root-placement",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Requires native admission without invoking a browser export.</summary>
    /// <param name="source">The actual builder output.</param>
    /// <returns>The owned canonical native scene.</returns>
    private static ModelDocument Native(LegacyModelDocument source)
    {
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        return Assert.IsType<ModelDocument>(scene);
    }

    /// <summary>Exercises the prepared generated-file route and its actual GLB importer.</summary>
    /// <param name="source">The original prepared model.</param>
    /// <returns>The admitted scene reconstructed from exact generated file bytes.</returns>
    private static ModelDocument Generated(LegacyModelDocument source)
    {
        var result = new ModelPreviewPreparation(source, 2).GetExportGlb(TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Triangles);
        var bytes = Assert.IsType<byte[]>(result.Glb);
        if (source.SkeletalAnimations.Any(static clip => clip.TransformBases.Count > 0))
            Assert.NotNull(ModelRoot.ParseGLB(bytes).Extras?["multitoolTransformBases"]);
        return Reopen(source, bytes);
    }

    /// <summary>Reopens encoded bytes through the same preparation used by direct native GLB viewing.</summary>
    /// <param name="source">The original identity used for import diagnostics.</param>
    /// <param name="bytes">Actual generated or historical output bytes.</param>
    /// <returns>The complete admitted scene.</returns>
    private static ModelDocument Reopen(LegacyModelDocument source, byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        return Assert.IsType<ModelDocument>(prepared.SharedScene);
    }

    /// <summary>Calculates triangle coordinates from a 22.5-degree root rotation, one-unit translation and explicit shear equations.</summary>
    /// <param name="xIntoY">The group placement's off-diagonal X contribution to Y.</param>
    /// <param name="yIntoX">The group placement's off-diagonal Y contribution to X.</param>
    /// <returns>Independent Y-up world coordinates at one quarter of the two-second source interval.</returns>
    private static Vector3[] RootPose(float xIntoY = 0, float yIntoX = 0)
    {
        var cosine = MathF.Cos(MathF.PI / 8);
        var sine = MathF.Sin(MathF.PI / 8);
        return [new(1, 0, -xIntoY),
            new(1 + cosine + yIntoX * sine, 0, -(xIntoY * (1 + cosine) + sine)),
            new(1 - sine + yIntoX * cosine, 0, -(xIntoY * (1 - sine) + cosine))];
    }

    /// <summary>Checks every vertex against independent coordinates using direct absolute pose evaluation.</summary>
    /// <param name="scene">A canonical or reopened scene.</param>
    /// <param name="seconds">The first clip's absolute sample time, or null for authored rest.</param>
    /// <param name="expected">Complete expected triangle coordinates.</param>
    private static void AssertPose(ModelDocument scene, float? seconds, Vector3[] expected)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        if (seconds is { } time) evaluator.EvaluateClip(pose, 0, time, token);
        else evaluator.EvaluateRest(pose, token);
        Assert.Single(pose.Instances);
        var positions = pose.GetWorldPositions(0).Span;
        Assert.Equal(expected.Length, positions.Length);
        for (var vertex = 0; vertex < positions.Length; vertex++)
            Assert.True(Vector3.Distance(expected[vertex], positions[vertex]) < .0001f,
                $"Vertex {vertex}: expected {expected[vertex]}, actual {positions[vertex]}.");
    }

    /// <summary>Requires the same explicit compatibility failure from browser bytes and ordinary disk export.</summary>
    /// <param name="source">The natively supported model with an unsupported historical correction.</param>
    /// <param name="outputDirectory">The test-owned output directory.</param>
    /// <param name="message">The stable diagnostic identifying the original failure boundary.</param>
    private static void AssertHistoricalError(LegacyModelDocument source, string outputDirectory, string message)
    {
        var browser = Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildGlbBytes(source));
        var saved = Assert.Throws<InvalidDataException>(() => GltfModelExporter.Save(source, outputDirectory,
            "unsupported-root", TestContext.Current.CancellationToken));
        Assert.Contains(message, browser.Message, StringComparison.Ordinal);
        Assert.Contains(message, saved.Message, StringComparison.Ordinal);
    }
}
