namespace AweMultitool.Core.Formats.Mesh.Conversion;

public enum ModelAlphaMode
{
    Opaque,
    Mask,
    Blend,

    /// <summary>
    ///     Additive: the surface adds its colour to what is already drawn, so black contributes
    ///     nothing and the art's black background disappears.
    /// </summary>
    /// <remarks>
    ///     The game reaches this through <c>C3DObject::SetAlpha</c> (<c>0x40e4a0</c>), which sets
    ///     source blend to SRCALPHA and destination blend to ONE on every material of the entity's
    ///     shape, and flags it for the renderer's second pass — depth-tested, depth-write off, sorted
    ///     back to front. glTF has no additive mode, so this exports as <c>BLEND</c> plus a
    ///     <c>blend: "add"</c> material extra the viewer acts on.
    /// </remarks>
    Add
}