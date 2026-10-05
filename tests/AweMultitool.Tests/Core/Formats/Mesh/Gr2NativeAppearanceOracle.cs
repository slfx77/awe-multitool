// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks retained native rest appearance against literal Gr2BindShearFixture facts, independently of compatibility conversion.</summary>
/// <remarks>The fixture stores two bones, identity authored inverse binds, a unit triangle and one Bone_28 palette entry.
/// Its native parent scale block is transposed once into scene rows (M21=2), while the separate optional outer
/// placement retains M12=2. Expectations never invoke a builder, adapter, inverse reconstruction or pose evaluator.</remarks>
internal static class Gr2NativeAppearanceOracle
{
    private static readonly int[] SingleModelBasisChildren = [3];
    private static readonly int[] MultipleModelBasisChildren = [3, 7];
    private static readonly string[] JointNames = ["Bone_00", "Bone_28"];
    private static readonly int[] TriangleIndices = [0, 1, 2];

    /// <summary>Checks the exact collapsed native hierarchy, original frames, authored binds and unchanged source geometry.</summary>
    /// <param name="actual">The prepared native document, including any independently tested animation or unresolved material.</param>
    /// <param name="skinned">Whether the fixture contains four byte-weight slots or one rigid bone attachment.</param>
    /// <param name="multipleModels">Whether the fixture combines two independent rigs, both with sheared placements and the second translated five units.</param>
    /// <param name="shearedPlacement">Whether a single fixture uses its optional sheared placement; ignored for the always-sheared multiple-model fixture.</param>
    /// <remarks>Materials, image bytes, animation channels and caller-buffer ownership are asserted by the containing tests.
    /// This checks rest structure even when clips are present and performs no unresolved-material admission.</remarks>
    internal static void AssertRestStructure(ModelDocument actual, bool skinned, bool multipleModels,
        bool shearedPlacement = false)
    {
        Assert.NotNull(actual);
        var modelCount = multipleModels ? 2 : 1;
        Assert.Equal("Granny2", actual.SourceFormat);
        Assert.Equal(0, actual.DefaultSceneIndex);
        Assert.Equal(modelCount * 4 + 1, actual.Nodes.Count);
        Assert.Equal(modelCount, actual.Meshes.Count);
        Assert.Equal(modelCount, actual.Skins.Count);
        var basisIndex = modelCount * 4;
        Assert.Equal(basisIndex, Assert.Single(Assert.Single(actual.Scenes).RootNodeIndices));
        var basis = actual.Nodes[basisIndex];
        Assert.Equal(multipleModels ? MultipleModelBasisChildren : SingleModelBasisChildren, basis.Children);
        Assert.Null(basis.Granny2Transform);
        Assert.Null(basis.MeshIndex);
        Assert.Null(basis.SkinIndex);
        Assert.Null(basis.RigidSkinBinding);
        AssertPresentationBasis(basis.LocalTransform);
        for (var model = 0; model < modelCount; model++)
        {
            var first = model * 4;
            var parent = actual.Nodes[first];
            var child = actual.Nodes[first + 1];
            var mesh = actual.Nodes[first + 2];
            var placement = actual.Nodes[first + 3];
            Assert.Equal(model == 0 ? "Bone_00" : "Bone_00_2", parent.Name);
            Assert.Equal(model == 0 ? "Bone_28" : "Bone_28_2", child.Name);
            Assert.Equal(new[] { first + 1 }, parent.Children);
            Assert.Equal(skinned ? [] : new[] { first + 2 }, child.Children);
            Assert.Empty(mesh.Children);
            Assert.Equal(skinned ? [first, first + 2] : new[] { first }, placement.Children);
            AssertBone(parent, model, 0, parentIndex: -1);
            AssertBone(child, model, 1, parentIndex: 0);
            Assert.Null(placement.Granny2Transform);
            Assert.Null(placement.MeshIndex);
            Assert.Null(placement.SkinIndex);
            Assert.Null(placement.RigidSkinBinding);
            var expectedPlacement = Matrix4x4.Identity;
            if (multipleModels || shearedPlacement) expectedPlacement.M12 = 2;
            if (model == 1) expectedPlacement.M41 = 5;
            Assert.Equal(expectedPlacement, placement.LocalTransform);
            Assert.Equal(Matrix4x4.Identity, mesh.LocalTransform);
            Assert.Null(mesh.Granny2Transform);
            Assert.Equal(model, mesh.MeshIndex);
            Assert.Equal(skinned ? model : (int?)null, mesh.SkinIndex);
            Assert.Equal(skinned ? null : new SceneRigidSkinBinding(model, 1), mesh.RigidSkinBinding);
            var skin = actual.Skins[model];
            Assert.Equal(SceneSkinBindMode.InverseBind, skin.BindMode);
            Assert.Equal(new[] { first, first + 1 }, skin.JointNodeIndices);
            Assert.Equal(first, skin.SkeletonRootNodeIndex);
            Assert.Equal(2, skin.InverseBindMatrices.Count);
            AssertMatrixBits(Matrix4x4.Identity, skin.InverseBindMatrices[0]);
            AssertMatrixBits(Matrix4x4.Identity, skin.InverseBindMatrices[1]);
            var names = JsonNode.Parse(Assert.IsType<string>(skin.ExtrasJson))!["aweJointNames"]!.AsArray();
            Assert.Equal(JointNames, names.Select(static name => name!.GetValue<string>()));
            AssertPrimitive(Assert.Single(actual.Meshes[model].Primitives), skinned, model);
        }
    }

    /// <summary>Provides independent literal world-space rest points after the fixture's retained shear, placement and Y-up presentation.</summary>
    /// <param name="multipleModels">Whether to include the second always-sheared model translated five units along X.</param>
    /// <param name="shearedPlacement">Whether a single fixture includes the separate M12=2 placement.</param>
    /// <returns>One or two owned three-point arrays, without sampling or reading the actual document.</returns>
    /// <remarks>For source (x,y,0), the native parent produces (x+2y,y,0). A sheared outer placement
    /// then produces (x+2y,2x+5y,0); the Y-up presentation changes (x,y,z) to (x,z,-y).
    /// Consumers allow only their existing small floating-point tolerance for the presentation rotation.</remarks>
    internal static Vector3[][] ExpectedRestPositions(bool multipleModels, bool shearedPlacement = false)
    {
        Vector3[] first = multipleModels || shearedPlacement
            ? [Vector3.Zero, new(1, 0, -2), new(2, 0, -5)]
            : [Vector3.Zero, Vector3.UnitX, new(2, 0, -1)];
        return multipleModels
            ? [first, [new(5, 0, 0), new(6, 0, -2), new(7, 0, -5)]]
            : [first];
    }

    /// <summary>Checks the original finite transform flags, raw frame and source-bone metadata without evaluating any curve.</summary>
    /// <param name="node">The exact collapsed bone node.</param><param name="model">Original model ordinal.</param>
    /// <param name="bone">Original palette ordinal, zero for the sheared parent and one for the identity child.</param>
    /// <param name="parentIndex">The original source parent index, independent of global node indexing.</param>
    private static void AssertBone(SceneNode node, int model, int bone, int parentIndex)
    {
        var frame = Assert.IsType<SceneGranny2Frame>(node.Granny2Transform);
        Assert.Equal((SceneGranny2TransformComponents)7, frame.Components);
        Assert.Equal(SceneGranny2Precision.Pc24, frame.Precision);
        Assert.Equal(Vector3.Zero, frame.Transform.Translation);
        Assert.Equal(Quaternion.Identity, frame.Transform.Rotation);
        var expected = Matrix4x4.Identity;
        if (bone == 0) expected.M21 = 2;
        AssertMatrixBits(expected, frame.Transform.ScaleShear);
        Assert.Equal(expected, node.LocalTransform);
        Assert.Null(node.LocalTrs);
        Assert.Null(node.MeshIndex);
        Assert.Null(node.SkinIndex);
        Assert.Null(node.RigidSkinBinding);
        var evidence = JsonNode.Parse(Assert.IsType<string>(node.ExtrasJson))!["aweGr2Bone"]!;
        Assert.Equal(model, evidence["model"]!.GetValue<int>());
        Assert.Equal(bone, evidence["bone"]!.GetValue<int>());
        Assert.Equal(parentIndex, evidence["sourceParent"]!.GetValue<int>());
    }

    /// <summary>Checks every vertex lane, triangle index, material binding and ordered source influence against the encoded fixture.</summary>
    /// <param name="primitive">The actual single-triangle primitive.</param><param name="skinned">Whether byte influence rows are expected.</param>
    /// <param name="materialIndex">The independent original material's ordinal.</param>
    private static void AssertPrimitive(ScenePrimitive primitive, bool skinned, int materialIndex)
    {
        SceneVertex[] vertices =
        [
            new(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
            new(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
            new(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
        ];
        Assert.Equal(vertices, primitive.Vertices);
        Assert.Equal(TriangleIndices, primitive.Indices);
        Assert.Equal(materialIndex, primitive.MaterialIndex);
        Assert.Empty(primitive.MorphTargets);
        if (!skinned)
        {
            Assert.Null(primitive.SkinInfluences);
            return;
        }
        var influences = Assert.IsType<SceneSkinInfluences>(primitive.SkinInfluences);
        Assert.Equal(4, influences.InfluencesPerVertex);
        Assert.Equal(12, influences.JointIndices.Count);
        Assert.Equal(12, influences.Weights.Count);
        var bytes = Assert.IsAssignableFrom<IReadOnlyList<byte>>(influences.Granny2FourWeightBytes);
        Assert.Equal(12, bytes.Count);
        for (var vertex = 0; vertex < 3; vertex++)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                var lane = vertex * 4 + slot;
                Assert.Equal(1, influences.JointIndices[lane]);
                Assert.Equal(slot == 0 ? (byte)255 : (byte)0, bytes[lane]);
                Assert.Equal(slot == 0 ? 0x3f800000 : 0, BitConverter.SingleToInt32Bits(influences.Weights[lane]));
            }
        }
    }

    /// <summary>Checks the intended source Z-up to presentation Y-up rotation independently of quaternion conversion rounding.</summary>
    /// <param name="actual">The outer presentation matrix only.</param>
    private static void AssertPresentationBasis(Matrix4x4 actual)
    {
        Assert.InRange(Vector3.Distance(Vector3.Transform(Vector3.Zero, actual), Vector3.Zero), 0, .000001f);
        Assert.InRange(Vector3.Distance(Vector3.Transform(Vector3.UnitX, actual), Vector3.UnitX), 0, .000001f);
        Assert.InRange(Vector3.Distance(Vector3.Transform(Vector3.UnitY, actual), -Vector3.UnitZ), 0, .000001f);
        Assert.InRange(Vector3.Distance(Vector3.Transform(Vector3.UnitZ, actual), Vector3.UnitY), 0, .000001f);
        Assert.Equal(0f, actual.M14);
        Assert.Equal(0f, actual.M24);
        Assert.Equal(0f, actual.M34);
        Assert.Equal(1f, actual.M44);
    }

    /// <summary>Requires every retained raw affine lane to keep its original Float32 bits, including zero signs.</summary>
    /// <param name="expected">The literal fixture matrix.</param><param name="actual">The copied source matrix.</param>
    private static void AssertMatrixBits(Matrix4x4 expected, Matrix4x4 actual)
    {
        float[] left = [expected.M11, expected.M12, expected.M13, expected.M14,
            expected.M21, expected.M22, expected.M23, expected.M24,
            expected.M31, expected.M32, expected.M33, expected.M34,
            expected.M41, expected.M42, expected.M43, expected.M44];
        float[] right = [actual.M11, actual.M12, actual.M13, actual.M14,
            actual.M21, actual.M22, actual.M23, actual.M24,
            actual.M31, actual.M32, actual.M33, actual.M34,
            actual.M41, actual.M42, actual.M43, actual.M44];
        for (var lane = 0; lane < left.Length; lane++)
            Assert.Equal(BitConverter.SingleToInt32Bits(left[lane]), BitConverter.SingleToInt32Bits(right[lane]));
    }
}
