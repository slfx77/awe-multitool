namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     The complete <c>.gam</c> value-type space. The engine's codec (<c>read_class</c> at
///     <c>0x473b30</c>) dispatches 0–6 through seven-entry jump tables and rejects everything above,
///     naming the codes in its error strings; the shipped data uses five of the seven.
/// </summary>
public enum GamValueKind
{
    /// <summary><c>EDIT_NONE</c>: no payload, size must be 0. Never written by the editor.</summary>
    None = 0,

    /// <summary>
    ///     <c>EDIT_ALPHA</c>: length-prefixed text, a count byte followed by that many characters.
    /// </summary>
    Text = 1,

    /// <summary>
    ///     <c>EDIT_BOOL</c>. Only <c>RotateToDest</c> uses this, once per object. The last byte is the
    ///     boolean; the leading three are struct spill the editor wrote from around an unaligned byte
    ///     member, which is why the raw values look like packed flags.
    /// </summary>
    Flags = 2,

    /// <summary><c>EDIT_FLOAT</c>: big-endian IEEE-754 single.</summary>
    Real = 3,

    /// <summary>
    ///     <c>EDIT_SPECIFIC</c>. Only <c>LightType</c> uses this, four times in the whole game; on the
    ///     wire it is identical to <see cref="Word" />.
    /// </summary>
    Enumeration = 4,

    /// <summary>
    ///     Payload-free like <see cref="None" /> — the engine's writer shares one body between them —
    ///     but unnamed: no string for it exists in the binary, and nothing ever registers it.
    /// </summary>
    Reserved = 5,

    /// <summary>
    ///     <c>EDIT_LONG</c>: a big-endian 32-bit word. Carries integers, booleans and four-character
    ///     codes alike — <c>ObjectID</c> holds <c>'3TRE'</c> where <c>SpriteIndex</c> holds a chunk
    ///     number.
    /// </summary>
    Word = 6
}