using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks source flipbooks through native adaptation and the retained absolute scene clock.</summary>
public sealed class NativeFlipbookAdmissionTests
{
    private const int FrameCount = 8;
    private const float AtomPeriodMs = 16384f / 20f;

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

    /// <summary>Native playback leaves legacy GLB frame metadata and the export adapter's unsupported-effect route unchanged.</summary>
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
    [InlineData("mixed-period")]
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
            case "mixed-period": frame = frame with { PeriodMs = 1000 }; break;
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

    /// <summary>Existing clips keep their exact source duration only when looping ends on a common flipbook cycle.</summary>
    /// <param name="compatible">Whether the authored interval spans exactly two native flipbook cycles.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingAnimationIntervalsAreNeverRewritten(bool compatible)
    {
        var document = Fixture();
        var duration = compatible ? 2 * (float)(AtomPeriodMs / 1000d) : 1f;
        var clip = new ModelSkeletalAnimation { Name = "world motion", Duration = duration };
        clip.MatrixTracks.Add(new ModelMatrixTrack(0, [0, duration], [Matrix4x4.Identity, Matrix4x4.Identity], ModelKeyframeInterpolation.StepNext));
        document.SkeletalAnimations.Add(clip);
        var accepted = NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, TestContext.Current.CancellationToken);
        Assert.Equal(compatible, accepted);
        Assert.Equal(duration, document.SkeletalAnimations[0].Duration);
        if (compatible)
        {
            Assert.NotNull(scene);
            Assert.Equal(duration, Assert.Single(scene.Animations).DurationSeconds);
            Assert.Single(scene.Animations[0].MatrixTracks);
        }
        else
        {
            Assert.Null(scene);
            Assert.Contains("interval", reason);
        }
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
    private static ModelDocument Fixture()
    {
        var document = new ModelDocument { Name = "atom scene", SourceKind = ModelSourceKind.Omt, SourceIdentity = "fixture:atoms" };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "face", MaterialIndex = 0, Indices = [0, 1, 2],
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
                    Name = "atom", MeshIndex = 0, Billboard = ModelBillboard.Axial,
                    Transform = Matrix4x4.CreateTranslation(1000 * (group + 1), frame, 0),
                    Flipbook = new ModelFlipbook(group == 0 ? 7 : -12, frame, FrameCount, AtomPeriodMs)
                });
            }
        }
        document.RecomputeTriangleCount();
        return document;
    }
}
