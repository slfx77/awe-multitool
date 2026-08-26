using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>
/// Proves the exporter's skinned path before any real Granny model exists to drive it: a hand-built
/// two-bone document must export to a valid skinned glTF, and its bind pose must reconstruct.
/// </summary>
public sealed class SkinnedExportTests
{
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

    private static ModelDocument BuildTwoBoneDocument()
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
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });

        var scene = new ModelScene { Name = "scene" };
        scene.RootNodeIndices.Add(0);
        scene.RootNodeIndices.Add(2);
        document.Scenes.Add(scene);

        document.Skins.Add(new ModelSkin
        {
            Name = "armature",
            JointNodeIndices = [0, 1],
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
        document.SkeletalAnimations.Add(clip);

        return document;
    }
}
