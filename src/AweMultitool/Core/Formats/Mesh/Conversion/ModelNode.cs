using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

public sealed class ModelNode
{
    public required string Name { get; init; }

    public int? MeshIndex { get; init; }

    public Matrix4x4 Transform { get; init; } = Matrix4x4.Identity;

    /// <summary>Optional historical Granny transform used only by explicit browser or ordinary interchange projection.</summary>
    /// <remarks>Exact native preparation and file export use <see cref="Transform"/>. Sources with unresolved binds explicitly require compatibility export.</remarks>
    public Matrix4x4? LegacyExportTransform { get; init; }

    /// <summary>
    ///     The skin in <see cref="LegacyModelDocument.Skins" /> that deforms this node's mesh, or
    ///     <see langword="null" /> for rigid geometry.
    /// </summary>
    public int? SkinIndex { get; init; }

    /// <summary>
    ///     The node's local transform as separate translation, rotation and scale, or
    ///     <see langword="null" /> to use <see cref="Transform" />.
    /// </summary>
    /// <remarks>
    ///     glTF animation targets translation, rotation and scale as separate channels, so a skeleton
    ///     carries them apart rather than as one matrix a channel would have to decompose. When set it
    ///     must compose to <see cref="Transform" />, so the flattening path can keep reading the matrix.
    /// </remarks>
    public ModelTrs? LocalTrs { get; init; }

    public List<int> ChildNodeIndices { get; } = [];

    /// <summary>
    ///     How a viewer should orient this node at render time, or <see langword="null" /> for ordinary
    ///     static geometry.
    /// </summary>
    /// <remarks>
    ///     glTF has no billboard concept, so the flag travels as node <c>extras</c> and reaches three.js
    ///     as <c>userData</c>. Exported to another tool the node is simply a quad facing the camera's
    ///     resting direction, which is the best a static format can do.
    /// </remarks>
    public ModelBillboard? Billboard { get; init; }

    /// <summary>
    ///     Marks this node (and everything under it) as the level's sky.
    /// </summary>
    /// <remarks>
    ///     The engine draws the sky dome centred on the camera, behind everything, so a viewer must
    ///     exclude it from framing and collision and re-centre it every frame. The flag travels as node
    ///     <c>extras</c> the same way <see cref="Billboard" /> does.
    /// </remarks>
    public bool Sky { get; init; }

    /// <summary>
    ///     This node is one frame of a flipbook animation, or <see langword="null" /> for ordinary
    ///     geometry.
    /// </summary>
    /// <remarks>
    ///     The export flattens hierarchy, so the frames of one animated sprite cannot rely on a shared
    ///     parent surviving; instead every frame carries the whole story — which group it belongs to,
    ///     which frame it is, how many exist and how fast they cycle — and the viewer reassembles the
    ///     groups from <c>extras</c>.
    /// </remarks>
    public ModelFlipbook? Flipbook { get; init; }
}
