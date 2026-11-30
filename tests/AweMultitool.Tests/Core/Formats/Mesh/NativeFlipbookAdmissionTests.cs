using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks source flipbooks through native adaptation and the retained absolute scene clock.</summary>
public sealed class NativeFlipbookAdmissionTests
{
    private const int FrameCount = 8;
    private const float AtomPeriodMs = 16384f / 20f;

    /// <summary>Standalone atom sequences frame all authored members without borrowing an unselected world mesh or rewriting capture content.</summary>
    [Fact]
    public void StandaloneFlipbooksRetainTheirOwnBoundsGeometryAndCaptureClock()
    {
        var document = Fixture();
        document.Scenes[0].RootNodeIndices.Remove(0);
        document.Nodes[0] = new ModelNode
        {
            Name = "unselected world",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(1000000, 1000000, 1000000)
        };
        var transforms = document.Nodes.Select(static node => node.Transform).ToArray();
        var vertices = document.Meshes[0].Primitives[0].Vertices.ToArray();
        var indices = document.Meshes[0].Primitives[0].Indices.ToArray();
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, token), reason);
        Assert.Equal(document.SourceIdentity, scene.SourceIdentity);
        Assert.Equal(transforms, scene.Nodes.Select(static node => node.LocalTransform));
        Assert.Equal(vertices.Select(static vertex => vertex.Position), scene.Meshes[0].Primitives[0].Vertices.Select(static vertex => vertex.Position));
        Assert.Equal(indices, scene.Meshes[0].Primitives[0].Indices);
        var bounds = NativeModelPreviewAdmission.Measure(scene, token);
        Assert.InRange(bounds.Minimum.X, 998, 1000);
        Assert.InRange(bounds.Maximum.X, 2001, 2002);
        Assert.InRange(bounds.Maximum.Y, 8, 9);

        Assert.True(NativeCaptureAdmission.TryAdapt(document, out var capture, out reason, token), reason);
        Assert.Equal(scene.SourceIdentity, capture.SourceIdentity);
        var evaluator = new ScenePoseEvaluator(capture, token);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, token);
        var time = (float)(AtomPeriodMs * 9 / 16000d);
        evaluator.EvaluateLayers(pose, CaptureAnimationPolicy.CreateLayers(capture, time, token), time, token);
        var presentation = new ScenePresentationWorkspace(capture, 0, token);
        presentation.Update(pose, NativeModelPreviewAdmission.Frame(bounds, 1).CreateFrame(1, 1), token);
        Assert.Equal(1 + FrameCount / 2, Assert.Single(Enumerable.Range(1, FrameCount), presentation.IsVisible));
        Assert.Equal(1 + FrameCount + FrameCount / 2, Assert.Single(Enumerable.Range(1 + FrameCount, FrameCount), presentation.IsVisible));
        var captureBounds = new CaptureSceneBounds(capture, 0, token).Measure(pose, token);
        Assert.NotNull(captureBounds);
        Assert.Equal(new Vector3(1000, 0, 0), captureBounds.Minimum);
        Assert.Equal(new Vector3(2001, 8, 0), captureBounds.Maximum);
        Assert.Equal(transforms, document.Nodes.Select(static node => node.Transform));
        Assert.Equal(vertices, document.Meshes[0].Primitives[0].Vertices);
        Assert.Equal(indices, document.Meshes[0].Primitives[0].Indices);
    }

    /// <summary>Complete groups share one explicit clip; exact boundaries, reverse seeks and loop-end sampling preserve their phases.</summary>
    [Fact]
    public void CompleteAtomGroupsUseTheExistingSceneClock()
    {
        var document = Fixture();
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, token), reason);
        var clip = Assert.Single(scene.Animations);
        var interval = (float)(AtomPeriodMs / 1000d);
        Assert.Equal(interval, clip.DurationSeconds);
        Assert.Empty(clip.MorphTracks);
        Assert.Empty(clip.TransformTracks);
        Assert.Empty(clip.MatrixTracks);
        Assert.Null(document.Animation);
        Assert.Empty(document.SkeletalAnimations);
        Assert.Equal("7", scene.Nodes[1].Presentation!.Flipbook!.GroupIdentity);
        Assert.Equal("-12", scene.Nodes[1 + FrameCount].Presentation!.Flipbook!.GroupIdentity);
        Assert.Equal(AtomPeriodMs / 1000d, scene.Nodes[1].Presentation!.Flipbook!.PeriodSeconds);
        Assert.Equal(FrameCount, scene.Nodes[1].Presentation!.Flipbook!.FrameCount);
        Assert.Equal(SceneBillboardMode.AxialY, scene.Nodes[1].Presentation!.Billboard);
        Assert.Equal(FrameCount - 1, scene.Nodes[FrameCount].Presentation!.Flipbook!.FrameIndex);

        var bounds = NativeModelPreviewAdmission.Measure(scene, token);
        Assert.Equal(Vector3.Zero, bounds.Minimum);
        Assert.Equal(new Vector3(1, 1, 0), bounds.Maximum);
        var camera = NativeModelPreviewAdmission.Frame(bounds, 1).CreateFrame(1, 1);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, token);
        var presentation = new ScenePresentationWorkspace(scene, 0, token);
        (float Time, int Frame)[] samples =
        [
            (0, 0), (interval / 8, 1), (MathF.BitDecrement(interval / 8), 0),
            (interval / 2, 4), (MathF.BitDecrement(interval), 7), (interval, 0), (interval / 2, 4)
        ];
        foreach (var (time, frame) in samples)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            presentation.Update(pose, camera, token);
            Assert.Equal(time, pose.SampleTimeSeconds);
            Assert.True(presentation.IsVisible(0));
            for (var group = 0; group < 2; group++)
            {
                for (var member = 0; member < FrameCount; member++)
                {
                    var node = 1 + group * FrameCount + member;
                    Assert.True(presentation.IsFlipbook(node));
                    Assert.Equal(member == frame, presentation.IsVisible(node));
                }
            }
        }
    }

    /// <summary>Group keys remain invariant machine identities even when the display culture changes numeric signs.</summary>
    [Fact]
    public void GroupIdentityDoesNotDependOnDisplayCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        var display = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        display.NumberFormat.NegativeSign = "minus";
        try
        {
            CultureInfo.CurrentCulture = display;
            Assert.True(NativeModelPreviewAdmission.TryAdapt(Fixture(), out var scene, out var reason,
                TestContext.Current.CancellationToken), reason);
            Assert.Equal("-12", scene.Nodes[1 + FrameCount].Presentation!.Flipbook!.GroupIdentity);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>Shared export preserves legacy frame tags and records the native clock without inventing standard animation channels.</summary>
    [Fact]
    public void LegacyExportsRetainEveryAuthoredFrameAndPeriod()
    {
        var document = Fixture();
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out _, out var reason, TestContext.Current.CancellationToken));
        Assert.Contains("Flipbook", reason);
        var (bytes, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(bytes);
        Assert.Equal(1 + 2 * FrameCount, triangles);
        var model = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(model.Extras?["multitoolSceneSource"]);
        Assert.NotNull(model.Extras?["multitoolPresentationAnimations"]);
        var tags = model.LogicalNodes.Select(static node => node.Extras?["flipbook"]?.GetValue<string>())
            .Where(static tag => tag is not null).ToArray();
        Assert.Equal(2 * FrameCount, tags.Length);
        Assert.Contains($"7:0:{FrameCount}:{AtomPeriodMs.ToString(CultureInfo.InvariantCulture)}", tags);
        Assert.Contains($"-12:7:{FrameCount}:{AtomPeriodMs.ToString(CultureInfo.InvariantCulture)}", tags);
        Assert.Empty(model.LogicalAnimations);
    }

    /// <summary>Incomplete, duplicate or conflicting groups remain unsupported rather than displaying an arbitrary subset.</summary>
    /// <param name="fault">The invalid source group relationship.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("count")]
    [InlineData("inconsistent-group-period")]
    public void InvalidGroupsAreRejectedBeforePublication(string fault)
    {
        var document = Fixture();
        var old = document.Nodes[1];
        var frame = old.Flipbook!;
        switch (fault)
        {
            case "missing": document.Scenes[0].RootNodeIndices.Remove(1); break;
            case "duplicate": frame = frame with { Frame = 1 }; break;
            case "count": frame = frame with { Count = 9 }; break;
            case "inconsistent-group-period": frame = frame with { PeriodMs = 1000 }; break;
        }
        document.Nodes[1] = new ModelNode { Name = old.Name, MeshIndex = old.MeshIndex, Transform = old.Transform, Flipbook = frame };
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    /// <summary>Invalid or underflowing source periods cannot create an unplayable native clip.</summary>
    /// <param name="periodMs">The source millisecond value that cannot supply a positive finite Float32 interval.</param>
    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.Epsilon)]
    public void InvalidPeriodsRequireFallback(float periodMs)
    {
        var document = Fixture();
        var old = document.Nodes[1];
        document.Nodes[1] = new ModelNode { Name = old.Name, MeshIndex = old.MeshIndex, Flipbook = old.Flipbook! with { PeriodMs = periodMs } };
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out var reason, TestContext.Current.CancellationToken));
        Assert.NotNull(reason);
    }

    /// <summary>Existing clips keep their exact authored duration even when it is not a common flipbook cycle.</summary>
    /// <param name="commonCycle">Whether the authored interval happens to span exactly two flipbook cycles.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingAnimationIntervalsAreNeverRewritten(bool commonCycle)
    {
        var document = Fixture();
        var duration = commonCycle ? 2 * (float)(AtomPeriodMs / 1000d) : 1f;
        var clip = new ModelSkeletalAnimation { Name = "world motion", Duration = duration };
        clip.MatrixTracks.Add(new ModelMatrixTrack(0, [0, duration], [Matrix4x4.Identity, Matrix4x4.Identity], ModelKeyframeInterpolation.StepNext));
        document.SkeletalAnimations.Add(clip);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        Assert.Equal(duration, document.SkeletalAnimations[0].Duration);
        Assert.Equal(duration, Assert.Single(scene.Animations).DurationSeconds);
        Assert.Single(scene.Animations[0].MatrixTracks);
    }

    /// <summary>Independent groups retain original periods while the synthetic seek-bar range is explicitly identified as a UI interval.</summary>
    [Fact]
    public void MixedPeriodsRetainIndependentCyclesAndExplicitTransportRange()
    {
        var document = Fixture(secondPeriodMs: 1500);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(1.5f, clip.DurationSeconds);
        Assert.Empty(clip.MorphTracks);
        Assert.Empty(clip.TransformTracks);
        Assert.Empty(clip.MatrixTracks);
        Assert.Null(document.Animation);
        Assert.Empty(document.SkeletalAnimations);
        Assert.Equal(AtomPeriodMs / 1000d, scene.Nodes[1].Presentation!.Flipbook!.PeriodSeconds);
        Assert.Equal(1.5d, scene.Nodes[1 + FrameCount].Presentation!.Flipbook!.PeriodSeconds);
        var policy = JsonNode.Parse(clip.ExtrasJson!)!["aweFlipbookPlayback"]!;
        Assert.Equal(2, policy["version"]!.GetValue<int>());
        Assert.Equal(1500f, policy["maximumPeriodMs"]!.GetValue<float>());
        Assert.Equal("maximum-authored-flipbook-period", policy["intervalPolicy"]!.GetValue<string>());
        Assert.Equal("absolute-presentation-seconds", policy["clock"]!.GetValue<string>());
        Assert.Equal("clip-local-only", policy["intervalWrap"]!.GetValue<string>());
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(document, out _, out reason,
            TestContext.Current.CancellationToken));
        Assert.Contains("Flipbook", reason);
    }

    /// <summary>Automatic local wraps never reset independent flipbook phases; absolute seeks deterministically restore both effects and geometry.</summary>
    /// <param name="authoredAnimation">Whether the source has a one-second matrix clip instead of a synthetic 1.5-second UI interval.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AbsolutePresentationTimeSurvivesUnrelatedClipWraps(bool authoredAnimation)
    {
        var document = Fixture(secondPeriodMs: 1500);
        if (authoredAnimation)
        {
            var clip = new ModelSkeletalAnimation { Name = "one-second motion", Duration = 1 };
            clip.MatrixTracks.Add(new ModelMatrixTrack(0, [0, 1],
                [Matrix4x4.Identity, Matrix4x4.CreateTranslation(8, 0, 0)], ModelKeyframeInterpolation.Linear));
            document.SkeletalAnimations.Add(clip);
        }
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, token), reason);
        Assert.Equal(authoredAnimation ? 1f : 1.5f, Assert.Single(scene.Animations).DurationSeconds);
        var bounds = NativeModelPreviewAdmission.Measure(scene, token);
        var camera = NativeModelPreviewAdmission.Frame(bounds, 1).CreateFrame(1, 1);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, token);
        var presentation = new ScenePresentationWorkspace(scene, 0, token);
        (float Local, double Absolute, int First, int Second)[] samples =
        [
            (0.1f, 0.1, 0, 0),
            (authoredAnimation ? 0.1f : 1.1f, 1.1, 2, 5),
            (0.1f, 3.1, 6, 0),
            (0.1f, 0.1, 0, 0),
            (authoredAnimation ? 0.1f : 1.1f, 1.1, 2, 5),
            (0, 0, 0, 0)
        ];
        foreach (var sample in samples)
        {
            evaluator.EvaluateClip(pose, 0, sample.Local, sample.Absolute, token);
            presentation.Update(pose, camera, token);
            Assert.Equal(sample.Local, pose.SampleTimeSeconds);
            Assert.Equal(sample.Absolute, pose.PresentationTimeSeconds);
            Assert.True(presentation.IsVisible(0));
            var first = Assert.Single(Enumerable.Range(1, FrameCount), presentation.IsVisible);
            var second = Assert.Single(Enumerable.Range(1 + FrameCount, FrameCount), presentation.IsVisible);
            Assert.Equal(1 + sample.First, first);
            Assert.Equal(1 + FrameCount + sample.Second, second);
            var expectedPosition = authoredAnimation ? new Vector3(sample.Local * 8, 0, 0) : Vector3.Zero;
            Assert.InRange(Vector3.Distance(expectedPosition, pose.GetWorldPositions(0).Span[0]), 0, 0.00001f);
        }
        Assert.Equal(AtomPeriodMs / 1000d, scene.Nodes[1].Presentation!.Flipbook!.PeriodSeconds);
        Assert.Equal(1.5d, scene.Nodes[1 + FrameCount].Presentation!.Flipbook!.PeriodSeconds);
    }

    /// <summary>A synthetic presentation clip cannot hide an authored morph domain that failed to produce channels.</summary>
    [Fact]
    public void PresentationClockDoesNotReplaceMissingMorphAnimation()
    {
        var document = Fixture();
        document.Animation = new ModelMorphAnimation("missing morph domain", [0, 1]);
        Assert.False(NativeModelPreviewAdmission.TryAdapt(document, out _, out var reason, TestContext.Current.CancellationToken));
        Assert.Contains("morph", reason);
    }

    /// <summary>Creates ordinary frameable geometry and two complete atom sequences with identical labels but independent source groups.</summary>
    /// <param name="secondPeriodMs">Optional independent period for the second source group.</param>
    private static LegacyModelDocument Fixture(float secondPeriodMs = AtomPeriodMs)
    {
        var document = new LegacyModelDocument { Name = "atom scene", SourceKind = ModelSourceKind.Omt, SourceIdentity = "fixture:atoms" };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "face",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "world", MeshIndex = 0 });
        var scene = new ModelScene { Name = "world", RootNodeIndices = { 0 } };
        document.Scenes.Add(scene);
        for (var group = 0; group < 2; group++)
        {
            for (var frame = 0; frame < FrameCount; frame++)
            {
                scene.RootNodeIndices.Add(document.Nodes.Count);
                document.Nodes.Add(new ModelNode
                {
                    Name = "atom",
                    MeshIndex = 0,
                    Billboard = ModelBillboard.Axial,
                    Transform = Matrix4x4.CreateTranslation(1000 * (group + 1), frame, 0),
                    Flipbook = new ModelFlipbook(group == 0 ? 7 : -12, frame, FrameCount, group == 0 ? AtomPeriodMs : secondPeriodMs)
                });
            }
        }
        document.RecomputeTriangleCount();
        return document;
    }
}
