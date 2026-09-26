using System.Globalization;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises real ASE pose parsing, native admission and absolute shared deformation samples.</summary>
public sealed class AseNativeAnimationTests
{
    private static readonly float[] ThreePoseTimes = [0, 1, 2];
    private static readonly float[] DelayedPoseTimes = [1, 2];
    private static readonly float[] SlowPoseTimes = [0, 5];

    /// <summary>Three authored poses interpolate directly and repeated seeks never accumulate deformation.</summary>
    [Fact]
    public void ParsedMorphPosesRetainExactSamplesAndPlaybackEnvelope()
    {
        var document = Build(Object("moving-apex",
            (0, new Vector3(0, 0, 2)), (4800, new Vector3(-1.5f, 0, 1)),
            (9600, new Vector3(1.5f, 0, 0.5f))));
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal("pose-fixture", clip.Name);
        Assert.Equal(2f, clip.DurationSeconds);
        Assert.Equal(ThreePoseTimes, Assert.Single(clip.MorphTracks).Times);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(2, primitive.MorphTargets.Count);
        Assert.All(primitive.Vertices, static vertex => Assert.Equal(Vector3.UnitZ, vertex.Normal));

        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        (float Time, Vector3 Apex)[] samples =
        [
            (0, new Vector3(0, 2, 0)), (0.5f, new Vector3(-0.75f, 1.5f, 0)),
            (1, new Vector3(-1.5f, 1, 0)), (1.5f, new Vector3(0, 0.75f, 0)),
            (2, new Vector3(1.5f, 0.5f, 0)), (0, new Vector3(0, 2, 0)),
            (0.5f, new Vector3(-0.75f, 1.5f, 0))
        ];
        foreach (var (time, apex) in samples)
        {
            evaluator.EvaluateClip(pose, 0, time, TestContext.Current.CancellationToken);
            AssertPose(pose, 0, apex);
            Assert.Equal(2f, pose.AuthoredDurationSeconds);
        }
    }

    /// <summary>Independent mesh domains and repeated instances retain absolute time rather than the document's first envelope.</summary>
    [Fact]
    public void MeshLocalTimingAndRepeatedInstancesRetainTheirOwnDomains()
    {
        var document = Build(
            Object("same", (4800, new Vector3(0, 0, 2)), (9600, new Vector3(2, 0, 2))),
            Object("same", (0, new Vector3(0, 0, 2)), (24000, new Vector3(0, 0, 4))));
        Assert.Equal(2f, document.Animation!.FrameTimes[^1]);
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        document.Scenes[0].RootNodeIndices.Add(2);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(5f, clip.DurationSeconds);
        Assert.Equal(3, clip.MorphTracks.Count);
        Assert.Equal(DelayedPoseTimes, clip.MorphTracks[0].Times);
        Assert.Equal(SlowPoseTimes, clip.MorphTracks[1].Times);
        Assert.Equal(DelayedPoseTimes, clip.MorphTracks[2].Times);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        evaluator.EvaluateClip(pose, 0, 0, TestContext.Current.CancellationToken);
        AssertPose(pose, 0, new Vector3(0, 2, 0));
        evaluator.EvaluateClip(pose, 0, 1.5f, TestContext.Current.CancellationToken);
        AssertPose(pose, 0, new Vector3(1, 2, 0));
        AssertPose(pose, 1, new Vector3(0, 2.6f, 0));
        AssertPose(pose, 2, new Vector3(1, 2, 0));
        evaluator.EvaluateClip(pose, 0, 5, TestContext.Current.CancellationToken);
        AssertPose(pose, 0, new Vector3(2, 2, 0));
        AssertPose(pose, 1, new Vector3(0, 4, 0));
        AssertPose(pose, 2, new Vector3(2, 2, 0));
    }

    /// <summary>More than sixteen coincident frames preserve file order through parsing and select the final authored pose.</summary>
    [Fact]
    public void CoincidentFramesKeepAuthoredOrderThroughParsingAndNativeSampling()
    {
        var frames = new List<(int Time, Vector3 Apex)> { (9600, new Vector3(40, 0, 1)) };
        for (var index = 0; index < 33; index++) frames.Add((4800, new Vector3(index, 0, 1)));
        frames.Add((0, new Vector3(0, 0, 2)));
        var parsed = AseParser.Parse(Header + Object("coincident", [.. frames]), "pose-fixture");
        var parsedFrames = Assert.Single(parsed.Objects).Frames;
        Assert.Equal(0, parsedFrames[0].TimeValue);
        Assert.Equal(9600, parsedFrames[^1].TimeValue);
        for (var index = 0; index < 33; index++)
        {
            Assert.Equal(4800, parsedFrames[index + 1].TimeValue);
            Assert.Equal(index, parsedFrames[index + 1].Vertices[2].X);
        }
        var document = AseSceneBuilder.Build(parsed, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(2f, clip.DurationSeconds);
        Assert.Equal(ThreePoseTimes, Assert.Single(clip.MorphTracks).Times);
        Assert.Equal(34, Assert.Single(Assert.Single(scene.Meshes).Primitives).MorphTargets.Count);
        var evaluator = new ScenePoseEvaluator(scene, TestContext.Current.CancellationToken);
        var pose = evaluator.CreateWorkspace(0, 1024 * 1024, TestContext.Current.CancellationToken);
        evaluator.EvaluateClip(pose, 0, 0.5f, TestContext.Current.CancellationToken);
        AssertPose(pose, 0, new Vector3(16, 1.5f, 0));
        evaluator.EvaluateClip(pose, 0, 1, TestContext.Current.CancellationToken);
        AssertPose(pose, 0, new Vector3(32, 1, 0));
        evaluator.EvaluateClip(pose, 0, 1.5f, TestContext.Current.CancellationToken);
        AssertPose(pose, 0, new Vector3(36, 1, 0));
    }

    /// <summary>Builds the production parser and game conversion output from complete ASE objects.</summary>
    /// <param name="objects">Geometry objects with explicit source tick times.</param>
    /// <returns>The same normalized document consumed by GUI previews and portable exports.</returns>
    private static LegacyModelDocument Build(params string[] objects) =>
        AseSceneBuilder.Build(AseParser.Parse(Header + string.Concat(objects), "pose-fixture"));

    /// <summary>Compares indexed geometry in the sampled world pose.</summary>
    /// <param name="pose">The successfully published absolute sample.</param>
    /// <param name="instance">The exact mesh placement index.</param>
    /// <param name="apex">Expected Y-up triangle apex after ASE coordinate conversion.</param>
    private static void AssertPose(ScenePoseWorkspace pose, int instance, Vector3 apex)
    {
        var positions = pose.GetWorldPositions(instance).Span;
        Assert.Equal(3, positions.Length);
        Assert.Equal(new Vector3(-2, -1, 0), positions[0]);
        Assert.Equal(new Vector3(2, -1, 0), positions[1]);
        Assert.InRange(Vector3.Distance(apex, positions[2]), 0, 0.00001f);
    }

    /// <summary>Creates real parser input with shared triangle topology and explicit normals at every pose.</summary>
    /// <param name="name">The authored object label, which need not be unique.</param>
    /// <param name="frames">Pose tick times and Z-up apex coordinates in authored file order.</param>
    /// <returns>A complete ASE geometry object containing every supplied frame.</returns>
    private static string Object(string name, params (int Time, Vector3 Apex)[] frames)
    {
        var text = new StringBuilder("*GEOMOBJECT { *NODE_NAME \"").Append(name)
            .Append("\" *MATERIAL_REF 0 *MESH_ANIMATION {\n");
        foreach (var (time, apex) in frames)
        {
            text.Append(string.Create(CultureInfo.InvariantCulture, $$"""
                *MESH {
                    *TIMEVALUE {{time}}
                    *MESH_NUMVERTEX 3
                    *MESH_NUMFACES 1
                    *MESH_VERTEX_LIST {
                        *MESH_VERTEX 0 -2 0 -1
                        *MESH_VERTEX 1 2 0 -1
                        *MESH_VERTEX 2 {{apex.X}} {{apex.Y}} {{apex.Z}}
                    }
                    *MESH_FACE_LIST {
                        *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_MTLID 0
                    }
                    *MESH_NORMALS {
                        *MESH_FACENORMAL 0 0 -1 0
                        *MESH_VERTEXNORMAL 0 0 -1 0
                        *MESH_VERTEXNORMAL 1 0 -1 0
                        *MESH_VERTEXNORMAL 2 0 -1 0
                    }
                }
                """)).AppendLine();
        }
        return text.AppendLine("} }").ToString();
    }

    private const string Header = """
        *3DSMAX_ASCIIEXPORT 200
        *SCENE {
            *SCENE_FIRSTFRAME 0
            *SCENE_LASTFRAME 300
            *SCENE_FRAMESPEED 30
            *SCENE_TICKSPERFRAME 160
        }
        *MATERIAL_LIST {
            *MATERIAL_COUNT 1
            *MATERIAL 0 {
                *MATERIAL_NAME "peach"
                *MATERIAL_DIFFUSE 0.8 0.4 0.2
                *MATERIAL_TRANSPARENCY 0
            }
        }

        """;
}
