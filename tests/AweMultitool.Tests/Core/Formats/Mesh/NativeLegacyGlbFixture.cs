using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Builds small real legacy-export inputs with explicit duplicate placements, game presentation and matrix animation.</summary>
internal static class NativeLegacyGlbFixture
{
    /// <summary>Creates a gray world triangle and overlapping red/green sprite frames with a one-second authored period.</summary>
    /// <returns>A source document usable by portable tests and the existing reflected consumer fixture helper.</returns>
    internal static LegacyModelDocument Effects()
    {
        var document = new LegacyModelDocument
        {
            Name = "Legacy effects",
            SourceKind = ModelSourceKind.Omt,
            SourceIdentity = "fixture:legacy-effects"
        };
        document.Materials.Add(new RenderMaterial
        {
            Name = "world",
            BaseColor = new Vector4(.15f, .15f, .15f, 1),
            Unlit = true,
            DoubleSided = true
        });
        document.Materials.Add(new RenderMaterial
        {
            Name = "red frame",
            BaseColor = new Vector4(1, 0, 0, 1),
            AlphaMode = ModelAlphaMode.Add,
            Unlit = true,
            DoubleSided = true
        });
        document.Materials.Add(new RenderMaterial
        {
            Name = "green frame",
            BaseColor = new Vector4(0, 1, 0, 1),
            AlphaMode = ModelAlphaMode.Add,
            Unlit = true,
            DoubleSided = true
        });
        document.Meshes.Add(Triangle(0));
        document.Meshes.Add(Triangle(1));
        document.Meshes.Add(Triangle(2));
        document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0 });
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Sky = true,
            Transform = Matrix4x4.CreateTranslation(0, 1000, 0)
        });
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Billboard = ModelBillboard.Axial,
            Transform = Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateTranslation(-50, 0, 0)
        });
        for (var frame = 0; frame < 2; frame++)
            document.Nodes.Add(new ModelNode
            {
                Name = "same",
                MeshIndex = frame + 1,
                Billboard = ModelBillboard.Spherical,
                Flipbook = new ModelFlipbook(7, frame, 2, 1000),
                Transform = Matrix4x4.CreateScale(.7f) * Matrix4x4.CreateTranslation(0, 0, .1f)
            });
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Billboard = ModelBillboard.Spherical,
            Transform = Matrix4x4.CreateTranslation(50, 0, 0)
        });
        document.Nodes.Add(new ModelNode
        {
            Name = "same",
            MeshIndex = 0,
            Transform = Matrix4x4.CreateTranslation(0, 0, -1)
        });
        document.Scenes.Add(new ModelScene { Name = "world", RootNodeIndices = { 0, 1, 2, 3, 4, 5, 6 } });
        document.RecomputeTriangleCount();
        return document;
    }

    /// <summary>Creates one child-weighted triangle with both a combined TRS/matrix clip and a matrix-only next-key clip.</summary>
    /// <param name="sourceKind">The explicit export routing policy; the geometry and authored controls stay identical.</param>
    /// <returns>Full shear controls and authored endpoint policies that ordinary TRS import cannot reconstruct.</returns>
    internal static LegacyModelDocument MatrixAnimation(ModelSourceKind sourceKind = ModelSourceKind.Granny2)
    {
        var document = new LegacyModelDocument
        {
            Name = "Legacy matrix",
            SourceKind = sourceKind,
            SourceIdentity = "fixture:legacy-matrix"
        };
        document.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true, DoubleSided = true });
        document.Meshes.Add(Triangle(0, skinned: true));
        document.Nodes.Add(new ModelNode
        {
            Name = "root",
            LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One),
            ChildNodeIndices = { 1 }
        });
        document.Nodes.Add(new ModelNode { Name = "scale-shear" });
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        // The legacy toolkit validates unique names across the complete armature, including unweighted ancestors.
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [1],
            InverseBindMatrices = [Matrix4x4.Identity],
            SkeletonRootNodeIndex = 0
        });
        document.Scenes.Add(new ModelScene { Name = "model", RootNodeIndices = { 0, 2 } });
        var first = Matrix4x4.Identity; first.M12 = .25f;
        var second = Matrix4x4.CreateScale(2, 1, 1); second.M12 = .75f; second.M41 = 2;
        var combined = new ModelSkeletalAnimation { Name = "combined", Duration = 2 };
        combined.Tracks.Add(new ModelBoneTrack(0, [0, 2], [Vector3.Zero, new Vector3(3, 0, 0)], null, null));
        combined.MatrixTracks.Add(new ModelMatrixTrack(1, [0, 1], [first, second], ModelKeyframeInterpolation.Linear));
        document.SkeletalAnimations.Add(combined);
        var matrixOnly = new ModelSkeletalAnimation { Name = "matrix only", Duration = 2 };
        matrixOnly.MatrixTracks.Add(new ModelMatrixTrack(1, [0, 1, 2], [second, first, Matrix4x4.Identity],
            ModelKeyframeInterpolation.StepNext));
        document.SkeletalAnimations.Add(matrixOnly);
        document.RecomputeTriangleCount();
        return document;
    }

    /// <summary>Creates one source-ordered triangle; optional skin weights bind every vertex to the matrix-driven palette entry zero.</summary>
    /// <param name="material">The independent world or sprite material index.</param>
    /// <param name="skinned">Whether the source participates in the one-joint matrix animation fixture.</param>
    /// <returns>A normal-preserving indexed mesh with no duplicate vertex positions.</returns>
    private static ModelMesh Triangle(int material, bool skinned = false)
    {
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = material,
            Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(new Vector3(-1, -1, 0), Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(new Vector3(1, -1, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(new Vector3(0, 1, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ],
            VertexSkin = skinned
                ? Enumerable.Repeat(new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0)), 3).ToArray()
                : null
        });
        return mesh;
    }
}
