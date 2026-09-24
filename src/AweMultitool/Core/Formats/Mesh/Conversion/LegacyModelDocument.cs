using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
///     Renderer-neutral scene description sitting between the game's parsers and the glTF exporter.
/// </summary>
/// <remarks>
///     Flat and index-referenced, mirroring glTF: nodes point at meshes by index, primitives at materials,
///     materials at textures. Level assembly adds geometry once and then one node per placement.
/// </remarks>
public sealed class LegacyModelDocument
{
    public required string Name { get; init; }

    /// <summary>The explicit parser family used to gate supported neutral scene adapters.</summary>
    public ModelSourceKind SourceKind { get; init; }

    /// <summary>The exact source identity supplied by the parser, when available; no filename inference is performed.</summary>
    public string? SourceIdentity { get; init; }

    /// <summary>An explicitly selected external animation source, distinct from the model's identity.</summary>
    public string? AnimationSourceIdentity { get; init; }

    /// <summary>Object-shaped source and explicit compatibility provenance retained by shared scene adaptation.</summary>
    public string? ExtrasJson { get; set; }

    /// <summary>Requires the explicitly recorded historical export projection when original bone binds have no valid inverse.</summary>
    /// <remarks>The reader also records provenance and rejects exact native admission through <see cref="NativePreviewLimitations"/>.</remarks>
    internal bool RequiresLegacyBindExport { get; set; }

    /// <summary>Source behaviors not represented by this document's normalized channels; native admission must report them.</summary>
    public List<string> NativePreviewLimitations { get; } = [];

    /// <summary>Source-content warnings retained by native previews without rejecting usable geometry or animation.</summary>
    public List<SceneDiagnostic> Diagnostics { get; } = [];

    public List<ModelScene> Scenes { get; } = [];

    public List<ModelNode> Nodes { get; } = [];

    public List<ModelMesh> Meshes { get; } = [];

    public List<RenderMaterial> Materials { get; } = [];

    public List<ModelTexture> Textures { get; } = [];

    /// <summary>Timing for the morph targets carried by this document's primitives.</summary>
    public ModelMorphAnimation? Animation { get; set; }

    /// <summary>
    ///     The skins this document's nodes deform through, or empty for the morph-only games.
    /// </summary>
    /// <remarks>
    ///     A non-empty list is what tells the exporter to take its node-tree path instead of flattening
    ///     the hierarchy into world matrices: a skeleton cannot survive flattening. The generations that
    ///     animate by whole-mesh morph never fill this, so their export is unchanged.
    /// </remarks>
    public List<ModelSkin> Skins { get; } = [];

    /// <summary>The skeletal animation clips, each a set of per-bone transform tracks.</summary>
    public List<ModelSkeletalAnimation> SkeletalAnimations { get; } = [];

    public int TriangleCount { get; set; }

    /// <summary>
    ///     Decides each material's wrap mode from the texture coordinates actually used with it.
    /// </summary>
    /// <remarks>
    ///     A material whose every coordinate lands inside the sheet is clamped; one that runs outside it
    ///     is tiling deliberately and keeps repeating. The tolerance covers coordinates that reach
    ///     exactly 0 or 1, which is the common case and not tiling.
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
    ///     Recomputes <see cref="TriangleCount" /> by walking the scene graph.
    /// </summary>
    /// <remarks>
    ///     Counting the mesh list instead would undercount an instanced document: a level places one
    ///     sprite quad under forty-seven tree nodes, and what the viewer draws is forty-seven of them.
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
