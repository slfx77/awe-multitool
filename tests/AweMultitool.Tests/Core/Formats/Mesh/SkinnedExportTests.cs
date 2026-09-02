using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Helpers;
using SharpGLTF.Schema2;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>
/// Proves the exporter's skinned path before any real Granny model exists to drive it: a hand-built
/// two-bone document must export to a valid skinned glTF, and its bind pose must reconstruct.
/// </summary>
public sealed class SkinnedExportTests
{
    private static readonly Matrix4x4 FirstScaleShear = new(
        1f, 0.2f, 0f, 0f,
        0.1f, 1f, 0f, 0f,
        0f, 0.3f, 1f, 0f,
        0f, 0f, 0f, 1f);

    private static readonly Matrix4x4 SecondScaleShear = new(
        2f, 0.5f, 0f, 0f,
        0.25f, 3f, 0.1f, 0f,
        0f, 0.4f, 4f, 0f,
        0f, 0f, 0f, 1f);

    [Fact]
    public void ATwoBoneDocumentExportsToAValidSkinnedGlb()
    {
        var document = BuildTwoBoneDocument();

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);

        Assert.NotNull(glb);
        Assert.Equal(2, triangles);
        GlbAssert.IsValid(glb!, "two-bone");
        SkinnedGlbAssert.IsSkinned(glb!, "two-bone", minNodes: 3, expectedJoints: 2, expectAnimation: true);
    }

    [Fact]
    public void SkinnedMeshInheritsSkyIntentFromItsAncestor()
    {
        var document = BuildTwoBoneDocument();
        var meshNodeIndex = document.Nodes.FindIndex(static node => node.MeshIndex is not null);
        var skyNodeIndex = document.Nodes.Count;
        document.Nodes.Add(new ModelNode { Name = "sky-parent", Sky = true });
        document.Nodes[skyNodeIndex].ChildNodeIndices.Add(meshNodeIndex);
        document.Scenes[0].RootNodeIndices.Remove(meshNodeIndex);
        document.Scenes[0].RootNodeIndices.Add(skyNodeIndex);

        var (glb, _) = GltfModelExporter.BuildGlbBytes(document);

        var root = ReadJsonChunk(Assert.IsType<byte[]>(glb));
        var meshNode = Assert.Single(root.GetProperty("nodes").EnumerateArray(), node =>
            node.TryGetProperty("mesh", out _) &&
            node.TryGetProperty("name", out var name) &&
            name.GetString() == "mesh");
        Assert.True(meshNode.GetProperty("extras").GetProperty("sky").GetBoolean());
    }

    [Fact]
    public void TheBindPoseReconstructsToTheRestVertices()
    {
        var document = BuildTwoBoneDocument();
        var skin = document.Skins[0];
        var primitive = document.Meshes[0].Primitives[0];

        // The bind global of each joint, from the node tree.
        var jointGlobals = new[] { Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 1, 0) };

        for (var v = 0; v < primitive.Vertices.Length; v++)
        {
            var rest = primitive.Vertices[v].Position;
            var binding = primitive.VertexSkin![v];
            Span<float> joints = [binding.Joints.X, binding.Joints.Y, binding.Joints.Z, binding.Joints.W];
            Span<float> weights = [binding.Weights.X, binding.Weights.Y, binding.Weights.Z, binding.Weights.W];

            var skinned = Vector3.Zero;
            for (var k = 0; k < 4; k++)
            {
                if (weights[k] <= 0f)
                {
                    continue;
                }

                var joint = (int)joints[k];
                // At the bind pose the joint's global times its inverse bind is the identity, so the
                // weighted sum must return the rest position — this is what proves the joint order,
                // the inverse bind matrices and the weights are all mutually consistent.
                var deform = skin.InverseBindMatrices[joint] * jointGlobals[joint];
                skinned += weights[k] * Vector3.Transform(rest, deform);
            }

            Assert.True(
                Vector3.Distance(skinned, rest) < 1e-4f,
                $"vertex {v}: reconstructed {skinned} from rest {rest}.");
        }
    }

    [Fact]
    public void MatrixTracksUseVersionedBinaryExtrasWithoutInventingGltfChannels()
    {
        var document = BuildTwoBoneDocument(includeMatrixAnimations: true);

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);

        Assert.NotNull(glb);
        Assert.Equal(2, triangles);
        var root = ReadJsonChunk(glb!);
        Assert.DoesNotContain(
            "AWE_matrix_animation",
            root.TryGetProperty("extensionsUsed", out var extensionsUsed)
                ? extensionsUsed.GetRawText()
                : string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "aweMatrixAnimations",
            root.TryGetProperty("extensionsRequired", out var extensionsRequired)
                ? extensionsRequired.GetRawText()
                : string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain("__aweMatrixSourceNode", root.GetRawText(), StringComparison.Ordinal);

        var metadata = root.GetProperty("extras").GetProperty("aweMatrixAnimations");
        Assert.Equal(1, metadata.GetProperty("version").GetInt32());
        var clips = metadata.GetProperty("clips").EnumerateArray().ToArray();
        Assert.Equal(2, clips.Length);
        Assert.Equal("wave", clips[0].GetProperty("name").GetString());
        Assert.Equal(0, clips[0].GetProperty("animation").GetInt32());
        Assert.Equal("LINEAR",
            clips[0].GetProperty("tracks")[0].GetProperty("interpolation").GetString());
        Assert.Equal("step", clips[1].GetProperty("name").GetString());
        Assert.False(clips[1].TryGetProperty("animation", out _));
        Assert.Equal("STEP_NEXT",
            clips[1].GetProperty("tracks")[0].GetProperty("interpolation").GetString());

        var linearTrack = clips[0].GetProperty("tracks")[0];
        var target = linearTrack.GetProperty("node").GetInt32();
        Assert.Equal("bone1_scaleShear",
            root.GetProperty("nodes")[target].GetProperty("name").GetString());
        var inputIndex = linearTrack.GetProperty("input").GetInt32();
        var outputIndex = linearTrack.GetProperty("output").GetInt32();
        var input = root.GetProperty("accessors")[inputIndex];
        var output = root.GetProperty("accessors")[outputIndex];
        Assert.Equal(5126, input.GetProperty("componentType").GetInt32());
        Assert.Equal("SCALAR", input.GetProperty("type").GetString());
        Assert.Equal(2, input.GetProperty("count").GetInt32());
        Assert.Equal(5126, output.GetProperty("componentType").GetInt32());
        Assert.Equal("MAT4", output.GetProperty("type").GetString());
        Assert.Equal(2, output.GetProperty("count").GetInt32());

        var standardAnimations = root.GetProperty("animations").EnumerateArray().ToArray();
        var standard = Assert.Single(standardAnimations);
        Assert.Equal("wave", standard.GetProperty("name").GetString());
        Assert.All(standard.GetProperty("channels").EnumerateArray(), channel =>
            Assert.Equal("rotation", channel.GetProperty("target").GetProperty("path").GetString()));

        using var stream = new MemoryStream(glb!, writable: false);
        var parsed = ModelRoot.ReadGLB(stream);
        Assert.Equal([0f, 1f], parsed.LogicalAccessors[inputIndex].AsScalarArray().ToArray());
        Assert.Equal(
            [FirstScaleShear, SecondScaleShear],
            parsed.LogicalAccessors[outputIndex].AsMatrix4x4Array().ToArray());
    }

    [Fact]
    public void DocumentWithoutMatrixTracksEmitsNoMatrixMetadata()
    {
        var (glb, _) = GltfModelExporter.BuildGlbBytes(BuildTwoBoneDocument());

        Assert.NotNull(glb);
        var root = ReadJsonChunk(glb!);
        Assert.False(root.TryGetProperty("extras", out var extras) &&
            extras.TryGetProperty("aweMatrixAnimations", out _));
        using var stream = new MemoryStream(glb!, writable: false);
        var parsed = ModelRoot.ReadGLB(stream);
        Assert.DoesNotContain(parsed.LogicalAccessors,
            accessor => accessor.Name?.Contains("/matrix-", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void MatrixTracksPreserveAcceptedNativeKnotsOutsideThePlaybackInterval()
    {
        var document = BuildTwoBoneDocument(includeMatrixAnimations: true);
        var clip = document.SkeletalAnimations[0];
        clip.MatrixTracks[0] = clip.MatrixTracks[0] with
        {
            Times = [-1f, 0f, 0f, 2f],
            Matrices =
            [
                FirstScaleShear,
                SecondScaleShear,
                FirstScaleShear,
                SecondScaleShear,
            ],
        };

        var (glb, _) = GltfModelExporter.BuildGlbBytes(document);

        Assert.NotNull(glb);
        var root = ReadJsonChunk(glb!);
        var inputIndex = root.GetProperty("extras")
            .GetProperty("aweMatrixAnimations")
            .GetProperty("clips")[0]
            .GetProperty("tracks")[0]
            .GetProperty("input")
            .GetInt32();
        using var stream = new MemoryStream(glb!, writable: false);
        var parsed = ModelRoot.ReadGLB(stream);
        Assert.Equal(
            [-1f, 0f, 0f, 2f],
            parsed.LogicalAccessors[inputIndex].AsScalarArray().ToArray());
    }

    [Fact]
    public void InvalidMatrixTrackIrIsRejectedBeforeExport()
    {
        AssertInvalid(document =>
        {
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with { Matrices = [FirstScaleShear] };
        }, "2 times and 1 matrices");

        AssertInvalid(document =>
        {
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with { NodeIndex = 99 };
        }, "does not exist");

        AssertInvalid(document =>
        {
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with { Times = [0f, float.NaN] };
        }, "non-finite time");

        AssertInvalid(document =>
        {
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with { Times = [1f, 0f] };
        }, "descending times");

        AssertInvalid(document =>
        {
            var collidingTrsClip = new ModelSkeletalAnimation
            {
                Name = "step",
                Duration = 1f,
            };
            collidingTrsClip.Tracks.Add(new ModelBoneTrack(
                NodeIndex: 1,
                Times: [0f, 1f],
                Translations: null,
                Rotations: [Quaternion.Identity, Quaternion.Identity],
                Scales: null));
            document.SkeletalAnimations.Add(collidingTrsClip);
        }, "ambiguous in the document");

        AssertInvalid(document =>
        {
            var invalid = SecondScaleShear;
            invalid.M21 = float.PositiveInfinity;
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with
            {
                Matrices = [FirstScaleShear, invalid],
            };
        }, "non-finite matrix");

        AssertInvalid(document =>
        {
            var invalid = SecondScaleShear;
            invalid.M44 = 0f;
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with
            {
                Matrices = [FirstScaleShear, invalid],
            };
        }, "non-affine matrix");

        AssertInvalid(document =>
        {
            var clip = document.SkeletalAnimations[0];
            clip.MatrixTracks[0] = clip.MatrixTracks[0] with
            {
                Interpolation = (ModelKeyframeInterpolation)99,
            };
        }, "unsupported interpolation");

        AssertInvalid(document =>
        {
            var clip = document.SkeletalAnimations[0];
            clip.Tracks.Add(new ModelBoneTrack(
                NodeIndex: 2,
                Times: [0f],
                Translations: [Vector3.Zero],
                Rotations: null,
                Scales: null));
        }, "also targeted by an ordinary TRS track");

        static void AssertInvalid(Action<ModelDocument> mutate, string expected)
        {
            var document = BuildTwoBoneDocument(includeMatrixAnimations: true);
            mutate(document);
            var error = Assert.Throws<InvalidDataException>(() =>
                GltfModelExporter.BuildGlbBytes(document));
            Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        }
    }

    private static ModelDocument BuildTwoBoneDocument(bool includeMatrixAnimations = false)
    {
        var document = new ModelDocument { Name = "two-bone" };

        // Two joints — a root, and a bone one unit up — and a mesh node bound to them.
        document.Nodes.Add(new ModelNode
        {
            Name = "root",
            LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One),
        });
        document.Nodes[0].ChildNodeIndices.Add(1);
        document.Nodes.Add(new ModelNode
        {
            Name = "bone1",
            Transform = Matrix4x4.CreateTranslation(0, 1, 0),
            LocalTrs = new ModelTrs(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One),
        });
        if (includeMatrixAnimations)
        {
            document.Nodes[1].ChildNodeIndices.Add(2);
            document.Nodes.Add(new ModelNode
            {
                Name = "bone1_scaleShear",
                Transform = Matrix4x4.Identity,
            });
        }

        var meshNodeIndex = document.Nodes.Count;
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });

        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        scene.RootNodeIndices.Add(meshNodeIndex);
        document.Scenes.Add(scene);

        document.Skins.Add(new ModelSkin
        {
            Name = "armature",
            JointNodeIndices = [0, includeMatrixAnimations ? 2 : 1],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)],
            SkeletonRootNodeIndex = 0,
        });

        // A quad: the lower edge rides joint 0, the upper edge joint 1.
        ModelVertex Vertex(float x, float y) =>
            new(new Vector3(x, y, 0), Vector3.UnitZ, Vector4.One, new Vector2(x, y));

        var mesh = new ModelMesh { Name = "quad" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "quad",
            Vertices = [Vertex(0, 0), Vertex(1, 0), Vertex(0, 1), Vertex(1, 1)],
            Indices = [0, 1, 2, 1, 3, 2],
            VertexSkin =
            [
                new ModelVertexSkin(new Vector4(0, 0, 0, 0), new Vector4(1, 0, 0, 0)),
                new ModelVertexSkin(new Vector4(0, 0, 0, 0), new Vector4(1, 0, 0, 0)),
                new ModelVertexSkin(new Vector4(1, 0, 0, 0), new Vector4(1, 0, 0, 0)),
                new ModelVertexSkin(new Vector4(1, 0, 0, 0), new Vector4(1, 0, 0, 0)),
            ],
        });
        document.Meshes.Add(mesh);

        // A clip that swings the upper bone.
        var clip = new ModelSkeletalAnimation { Name = "wave", Duration = 1f };
        clip.Tracks.Add(new ModelBoneTrack(
            NodeIndex: 1,
            Times: [0f, 1f],
            Translations: null,
            Rotations: [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)],
            Scales: null));
        if (includeMatrixAnimations)
        {
            clip.MatrixTracks.Add(new ModelMatrixTrack(
                NodeIndex: 2,
                Times: [0f, 1f],
                Matrices: [FirstScaleShear, SecondScaleShear],
                Interpolation: ModelKeyframeInterpolation.Linear));
        }
        document.SkeletalAnimations.Add(clip);

        if (includeMatrixAnimations)
        {
            var step = new ModelSkeletalAnimation { Name = "step", Duration = 1f };
            step.MatrixTracks.Add(new ModelMatrixTrack(
                NodeIndex: 2,
                Times: [0f, 1f],
                Matrices: [SecondScaleShear, FirstScaleShear],
                Interpolation: ModelKeyframeInterpolation.StepNext));
            document.SkeletalAnimations.Add(step);
        }

        return document;
    }

    private static JsonElement ReadJsonChunk(byte[] glb)
    {
        var chunkLength = BitConverter.ToInt32(glb, 12);
        using var document = JsonDocument.Parse(glb.AsMemory(20, chunkLength));
        return document.RootElement.Clone();
    }
}
