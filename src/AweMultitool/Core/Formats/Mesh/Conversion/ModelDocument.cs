using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
/// Renderer-neutral scene description sitting between the game's parsers and the glTF exporter.
/// </summary>
/// <remarks>
/// Flat and index-referenced, mirroring glTF: nodes point at meshes by index, primitives at materials,
/// materials at textures. Level assembly adds geometry once and then one node per placement.
/// </remarks>
public sealed class ModelDocument
{
    public required string Name { get; init; }

    public List<ModelScene> Scenes { get; } = [];

    public List<ModelNode> Nodes { get; } = [];

    public List<ModelMesh> Meshes { get; } = [];

    public List<RenderMaterial> Materials { get; } = [];

    public List<ModelTexture> Textures { get; } = [];

    /// <summary>Timing for the morph targets carried by this document's primitives.</summary>
    public ModelMorphAnimation? Animation { get; set; }

    /// <summary>
    /// The skins this document's nodes deform through, or empty for the morph-only games.
    /// </summary>
    /// <remarks>
    /// A non-empty list is what tells the exporter to take its node-tree path instead of flattening
    /// the hierarchy into world matrices: a skeleton cannot survive flattening. The generations that
    /// animate by whole-mesh morph never fill this, so their export is unchanged.
    /// </remarks>
    public List<ModelSkin> Skins { get; } = [];

    /// <summary>The skeletal animation clips, each a set of per-bone transform tracks.</summary>
    public List<ModelSkeletalAnimation> SkeletalAnimations { get; } = [];

    public int TriangleCount { get; set; }

    /// <summary>
    /// Decides each material's wrap mode from the texture coordinates actually used with it.
    /// </summary>
    /// <remarks>
    /// A material whose every coordinate lands inside the sheet is clamped; one that runs outside it
    /// is tiling deliberately and keeps repeating. The tolerance covers coordinates that reach
    /// exactly 0 or 1, which is the common case and not tiling.
    /// </remarks>
    public void ApplyTextureWrapFromUvBounds()
    {
        const float tolerance = 1f / 512f;

        var repeats = new bool[Materials.Count];
        foreach (var primitive in Meshes.SelectMany(mesh => mesh.Primitives))
        {
            if ((uint)primitive.MaterialIndex >= (uint)repeats.Length || repeats[primitive.MaterialIndex])
            {
                continue;
            }

            foreach (var uv in primitive.Vertices.Select(vertex => vertex.TexCoord))
            {
                if (uv.X < -tolerance || uv.X > 1f + tolerance ||
                    uv.Y < -tolerance || uv.Y > 1f + tolerance)
                {
                    repeats[primitive.MaterialIndex] = true;
                    break;
                }
            }
        }

        for (var i = 0; i < Materials.Count; i++)
        {
            Materials[i].RepeatTexture = repeats[i];
        }
    }

    /// <summary>
    /// Recomputes <see cref="TriangleCount"/> by walking the scene graph.
    /// </summary>
    /// <remarks>
    /// Counting the mesh list instead would undercount an instanced document: a level places one
    /// sprite quad under forty-seven tree nodes, and what the viewer draws is forty-seven of them.
    /// </remarks>
    public void RecomputeTriangleCount()
    {
        var perMesh = Meshes.Select(mesh => mesh.Primitives.Sum(p => p.TriangleCount)).ToArray();
        var visited = new HashSet<int>();
        var total = 0;

        var roots = Scenes.Count > 0
            ? Scenes.SelectMany(static s => s.RootNodeIndices)
            : Enumerable.Range(0, Nodes.Count);

        var pending = new Stack<int>(roots);
        while (pending.Count > 0)
        {
            var index = pending.Pop();
            if ((uint)index >= (uint)Nodes.Count || !visited.Add(index))
            {
                continue;
            }

            var node = Nodes[index];
            if (node.MeshIndex is { } meshIndex && (uint)meshIndex < (uint)perMesh.Length)
            {
                total += perMesh[meshIndex];
            }

            foreach (var child in node.ChildNodeIndices)
            {
                pending.Push(child);
            }
        }

        TriangleCount = total;
    }
}

public sealed class ModelScene
{
    public required string Name { get; init; }

    public List<int> RootNodeIndices { get; } = [];
}

public sealed class ModelNode
{
    public required string Name { get; init; }

    public int? MeshIndex { get; init; }

    public Matrix4x4 Transform { get; init; } = Matrix4x4.Identity;

    /// <summary>
    /// The skin in <see cref="ModelDocument.Skins"/> that deforms this node's mesh, or
    /// <see langword="null"/> for rigid geometry.
    /// </summary>
    public int? SkinIndex { get; init; }

    /// <summary>
    /// The node's local transform as separate translation, rotation and scale, or
    /// <see langword="null"/> to use <see cref="Transform"/>.
    /// </summary>
    /// <remarks>
    /// glTF animation targets translation, rotation and scale as separate channels, so a skeleton
    /// carries them apart rather than as one matrix a channel would have to decompose. When set it
    /// must compose to <see cref="Transform"/>, so the flattening path can keep reading the matrix.
    /// </remarks>
    public ModelTrs? LocalTrs { get; init; }

    public List<int> ChildNodeIndices { get; } = [];

    /// <summary>
    /// How a viewer should orient this node at render time, or <see langword="null"/> for ordinary
    /// static geometry.
    /// </summary>
    /// <remarks>
    /// glTF has no billboard concept, so the flag travels as node <c>extras</c> and reaches three.js
    /// as <c>userData</c>. Exported to another tool the node is simply a quad facing the camera's
    /// resting direction, which is the best a static format can do.
    /// </remarks>
    public ModelBillboard? Billboard { get; init; }

    /// <summary>
    /// Marks this node (and everything under it) as the level's sky.
    /// </summary>
    /// <remarks>
    /// The engine draws the sky dome centred on the camera, behind everything, so a viewer must
    /// exclude it from framing and collision and re-centre it every frame. The flag travels as node
    /// <c>extras</c> the same way <see cref="Billboard"/> does.
    /// </remarks>
    public bool Sky { get; init; }

    /// <summary>
    /// This node is one frame of a flipbook animation, or <see langword="null"/> for ordinary
    /// geometry.
    /// </summary>
    /// <remarks>
    /// The export flattens hierarchy, so the frames of one animated sprite cannot rely on a shared
    /// parent surviving; instead every frame carries the whole story — which group it belongs to,
    /// which frame it is, how many exist and how fast they cycle — and the viewer reassembles the
    /// groups from <c>extras</c>.
    /// </remarks>
    public ModelFlipbook? Flipbook { get; init; }
}

/// <summary>One frame's membership in a cycling sprite animation.</summary>
/// <param name="Group">Which animated sprite instance the frame belongs to.</param>
/// <param name="Frame">This node's position in the cycle.</param>
/// <param name="Count">Frames in the full cycle.</param>
/// <param name="PeriodMs">Milliseconds for one full cycle.</param>
public sealed record ModelFlipbook(int Group, int Frame, int Count, float PeriodMs);

/// <summary>
/// Playback timing for a document's morph targets.
/// </summary>
/// <remarks>
/// <paramref name="FrameTimes"/> holds one entry per pose in seconds, starting with the rest pose:
/// entry 0 is the base mesh and entry <c>i + 1</c> is morph target <c>i</c>. Playing the animation
/// means holding each pose's weight at 1 while every other is 0, interpolating in between.
/// </remarks>
public sealed record ModelMorphAnimation(string Name, IReadOnlyList<float> FrameTimes);

/// <summary>How a billboarded node tracks the camera.</summary>
public enum ModelBillboard
{
    /// <summary>Yaw only, staying upright. What a sprite tree does.</summary>
    Axial,

    /// <summary>Full facing, including pitch.</summary>
    Spherical,
}

public sealed class ModelMesh
{
    public required string Name { get; init; }

    public List<ModelPrimitive> Primitives { get; } = [];

    /// <summary>
    /// Timing for this mesh's own morph targets, when it brought its own.
    /// </summary>
    /// <remarks>
    /// A single-mesh document is described by <see cref="ModelDocument.Animation"/>, but a level
    /// merges many animated props that each keep their own clip — the school flag waves at its own
    /// rate, not the fan's. Carrying the times per mesh is what lets them all play together.
    /// </remarks>
    public IReadOnlyList<float>? FrameTimes { get; set; }
}

public sealed class ModelPrimitive
{
    public required string Name { get; init; }

    public int MaterialIndex { get; init; } = -1;

    public required ModelVertex[] Vertices { get; init; }

    public required int[] Indices { get; init; }

    /// <summary>
    /// Per-vertex skin bindings running parallel to <see cref="Vertices"/>, or <see langword="null"/>
    /// for rigid geometry. It is a separate array rather than fields on <see cref="ModelVertex"/> so
    /// that the morph-only pipeline that fills the vertex never has to know skinning exists.
    /// </summary>
    public IReadOnlyList<ModelVertexSkin>? VertexSkin { get; init; }

    /// <summary>
    /// Vertex position deltas from the rest pose, one array per animation frame after the first.
    /// Each inner array runs parallel to <see cref="Vertices"/>.
    /// </summary>
    /// <remarks>
    /// This is how the game's characters animate: no skeleton, just whole-mesh snapshots per
    /// keyframe. glTF calls them morph targets and stores them as deltas, so the rest pose is
    /// frame 0 and every later frame becomes one target.
    /// </remarks>
    public IReadOnlyList<Vector3[]> MorphTargets { get; init; } = [];

    public int TriangleCount => Indices.Length / 3;
}

public readonly record struct ModelVertex(
    Vector3 Position,
    Vector3 Normal,
    Vector4 Color,
    Vector2 TexCoord);

/// <summary>A node's local transform kept as its separate translation, rotation and scale.</summary>
public readonly record struct ModelTrs(Vector3 Translation, Quaternion Rotation, Vector3 Scale);

/// <summary>
/// One vertex's skin binding: up to four joints and their weights.
/// </summary>
/// <remarks>
/// <see cref="Joints"/> holds indices into the owning skin's joint list — glTF <c>JOINTS_0</c>
/// semantics — not node indices. Weights are expected to sum to one; a reader that finds more than
/// four influences keeps the four largest and renormalises.
/// </remarks>
public readonly record struct ModelVertexSkin(Vector4 Joints, Vector4 Weights);

/// <summary>The skeleton a skinned mesh deforms through.</summary>
public sealed class ModelSkin
{
    public required string Name { get; init; }

    /// <summary>The nodes that are joints, in the order the vertices' joint indices address them.</summary>
    public required int[] JointNodeIndices { get; init; }

    /// <summary>The inverse bind matrix for each joint, parallel to <see cref="JointNodeIndices"/>.</summary>
    public required Matrix4x4[] InverseBindMatrices { get; init; }

    /// <summary>The node the skeleton is rooted at, when one is distinguished.</summary>
    public int? SkeletonRootNodeIndex { get; init; }
}

/// <summary>One bone's animation: keyframed translation, rotation and scale over shared times.</summary>
/// <remarks>
/// Any of the three channels may be <see langword="null"/> when the bone does not animate it. Each
/// non-null channel runs parallel to <paramref name="Times"/>.
/// </remarks>
public sealed record ModelBoneTrack(
    int NodeIndex,
    IReadOnlyList<float> Times,
    IReadOnlyList<Vector3>? Translations,
    IReadOnlyList<Quaternion>? Rotations,
    IReadOnlyList<Vector3>? Scales);

/// <summary>How a matrix animation selects or interpolates its authored controls.</summary>
public enum ModelKeyframeInterpolation
{
    /// <summary>
    /// Uses the control belonging to the first knot strictly after the sample time, falling back
    /// to the final control after the final knot. This is Granny's degree-zero convention, not the
    /// previous-key discrete interpolation used by glTF.
    /// </summary>
    StepNext,

    /// <summary>
    /// Interpolates every matrix element between the controls surrounding Granny's next-knot
    /// lookup. It holds the first control before the first knot and extrapolates the final pair
    /// after the final knot, matching a degree-one Granny curve.
    /// </summary>
    Linear,
}

/// <summary>An authored local-matrix animation channel targeting one scene node.</summary>
/// <remarks>
/// Matrix channels remain separate from <see cref="ModelBoneTrack.Scales"/> because a full matrix
/// can contain shear that cannot be represented by a TRS scale vector. The times and matrices are
/// parallel and retain the source curve's native keys rather than renderer-specific resampling.
/// </remarks>
public sealed record ModelMatrixTrack(
    int NodeIndex,
    IReadOnlyList<float> Times,
    IReadOnlyList<Matrix4x4> Matrices,
    ModelKeyframeInterpolation Interpolation);

/// <summary>A skeletal animation clip — one set of per-bone tracks.</summary>
public sealed class ModelSkeletalAnimation
{
    public required string Name { get; init; }

    public List<ModelBoneTrack> Tracks { get; } = [];

    /// <summary>
    /// Full local-matrix channels that cannot be represented by the TRS tracks above.
    /// </summary>
    /// <remarks>
    /// Standard glTF animation has no matrix target. The GLB exporter therefore preserves these
    /// renderer-neutral channels in versioned application extras backed by binary matrix accessors;
    /// the bundled viewer consumes that sidecar without reducing shear to diagonal scale.
    /// </remarks>
    public List<ModelMatrixTrack> MatrixTracks { get; } = [];

    public float Duration { get; set; }
}

public sealed class RenderMaterial
{
    public required string Name { get; init; }

    public Vector4 BaseColor { get; set; } = Vector4.One;

    public int? TextureIndex { get; set; }

    public ModelAlphaMode AlphaMode { get; set; } = ModelAlphaMode.Opaque;

    public float AlphaCutoff { get; set; } = 0.5f;

    public bool DoubleSided { get; set; }

    /// <summary>
    /// Whether the texture should tile. False clamps it to its edges.
    /// </summary>
    /// <remarks>
    /// Set from the geometry rather than assumed: a UV island lying flush against the edge of its
    /// sheet pulls in the opposite edge under bilinear filtering, which shows up as a stripe of the
    /// wrong colour along a border. Clamping everything is equally wrong — plenty of surfaces here
    /// genuinely tile, reaching a <c>u</c> of 34.
    /// </remarks>
    public bool RepeatTexture { get; set; } = true;

    /// <summary>
    /// Whether to emit an unlit material. These are fixed-function-era surfaces whose colour is
    /// already baked, so unlit is usually closer to the original than a PBR response.
    /// </summary>
    public bool Unlit { get; set; } = true;
}

public sealed class ModelTexture
{
    public required string Name { get; init; }

    /// <summary>Already-encoded PNG. Nothing downstream sees raw pixels.</summary>
    public required byte[] PngBytes { get; init; }

    /// <summary>Source chunk id, used to deduplicate textures shared across materials.</summary>
    public int SourceChunkId { get; init; } = -1;

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>
    /// Whether the decoded image contains any pixel that is not fully opaque. This is what tells a
    /// material it needs alpha testing.
    /// </summary>
    public bool HasTransparency { get; init; }

    /// <summary>
    /// Whether any pixel's alpha is strictly between 0 and 255.
    /// </summary>
    /// <remarks>
    /// False for every OMT canvas by construction — the container stores a colour key, so the
    /// decoder emits 0 or 255 and nothing between — and that is why alpha testing was always the
    /// right mode for the first two generations. The later games ship loose Targas with real alpha
    /// ramps, and a soft edge run through a mask gets a hard cutoff at half opacity, which turns
    /// every feathered edge jagged. A texture that says so here gets blended instead.
    /// </remarks>
    public bool HasSoftAlpha { get; init; }
}

public enum ModelAlphaMode
{
    Opaque,
    Mask,
    Blend,

    /// <summary>
    /// Additive: the surface adds its colour to what is already drawn, so black contributes
    /// nothing and the art's black background disappears.
    /// </summary>
    /// <remarks>
    /// The game reaches this through <c>C3DObject::SetAlpha</c> (<c>0x40e4a0</c>), which sets
    /// source blend to SRCALPHA and destination blend to ONE on every material of the entity's
    /// shape, and flags it for the renderer's second pass — depth-tested, depth-write off, sorted
    /// back to front. glTF has no additive mode, so this exports as <c>BLEND</c> plus a
    /// <c>blend: "add"</c> material extra the viewer acts on.
    /// </remarks>
    Add,
}
