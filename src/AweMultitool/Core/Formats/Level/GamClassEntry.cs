using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Level;

/// <summary>One entity class: its <c>.gam</c> fourCC and the art its constructor compiles in.</summary>
public sealed class GamClassEntry
{
    /// <summary>The fourCC as it appears in a <c>.gam</c> file, e.g. <c>3PHO</c>.</summary>
    [JsonPropertyName("code")]
    public string Code { get; init; } = "";

    /// <summary>The C++ class registered for the code, e.g. <c>C3DPhoneBooth</c>.</summary>
    [JsonPropertyName("class")]
    public string Class { get; init; } = "";

    /// <summary>Constructor address in the game executable, for the evidence trail.</summary>
    [JsonPropertyName("ctor")]
    public string Ctor { get; init; } = "";

    /// <summary>The OMT container the constructor loads its shape from, if any.</summary>
    [JsonPropertyName("omt")]
    public string? Omt { get; init; }

    /// <summary>The <c>3DSh</c> chunk id inside <see cref="Omt" />.</summary>
    [JsonPropertyName("omtIndex")]
    public int? OmtIndex { get; init; }

    /// <summary>
    ///     The first <c>.ASE</c> the constructor registers. A fallback only: classes present in the
    ///     ASE class table should resolve their base mesh through it instead, because the first
    ///     registered animation is rarely the rest pose.
    /// </summary>
    [JsonPropertyName("ase")]
    public string? Ase { get; init; }

    /// <summary>
    ///     Every <c>.ASE</c> the constructor registers. The sequel has no ASE class table of its own,
    ///     so this is what its rest-pose search runs over.
    /// </summary>
    [JsonPropertyName("aseFiles")]
    public List<string>? AseFiles { get; init; }

    /// <summary>
    ///     The Granny mesh holding the class's bind pose — the sequel moved its characters to Granny,
    ///     so for those classes this is the body and <see cref="Ase" /> is a prop.
    /// </summary>
    [JsonPropertyName("grn")]
    public string? Grn { get; init; }

    /// <summary>Every Granny mesh the constructor binds: the bind pose plus its animations.</summary>
    [JsonPropertyName("grnFiles")]
    public List<string>? GrnFiles { get; init; }

    /// <summary>Exact engine animation registrations, separate from heuristic base-mesh selection.</summary>
    [JsonPropertyName("animationRegistrations")]
    public IReadOnlyList<GamAnimationRegistration>? AnimationRegistrations { get; init; }

    /// <summary>The sprite container the constructor compiles in, if any.</summary>
    [JsonPropertyName("sprite")]
    public string? Sprite { get; init; }

    /// <summary>The <c>Canv</c> chunk id inside <see cref="Sprite" />.</summary>
    [JsonPropertyName("spriteIndex")]
    public int? SpriteIndex { get; init; }

    /// <summary>
    ///     Whether the class raises the editor-only byte at <c>object+0xd0</c> in its constructor, which
    ///     makes the level loader hide every instance of it. These are the markers the designers saw and
    ///     the player did not: triggers, patrol points, camera nodes, checkpoints, load and start points.
    /// </summary>
    [JsonPropertyName("editorOnly")]
    public bool EditorOnly { get; init; }

    /// <summary>
    ///     Whether the class installs its own canvas and never reads the row's <c>SpriteDatabase</c> —
    ///     the atoms and the leaves, whose rows carry a stale editor icon instead.
    /// </summary>
    [JsonPropertyName("ignoresGamSprite")]
    public bool IgnoresGamSprite { get; init; }

    /// <summary>
    ///     A property the class's own <c>CreateSprite</c> tests before showing its sprite, beyond the
    ///     engine-wide <c>InitiallyVisible</c> check — <c>InitallyActive</c> on pickups (the game's own
    ///     spelling), <c>Activated</c> on light objects.
    /// </summary>
    [JsonPropertyName("spriteGate")]
    public string? SpriteGate { get; init; }

    /// <summary>
    ///     How the class un-hides itself at runtime, or <see langword="null" /> when it never does. This
    ///     is what makes <see cref="EditorOnly" /> a starting state rather than a verdict — the loader
    ///     hides these at load and the game shows them again, so the player does see them.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <c>storyGate</c>: the class reads the counter its <c>RequiredTask</c> names and shows itself
    ///         when <c>ExactLevel</c> matches or <c>RequiredLevel</c> is reached. <c>C3DArrow</c> alone —
    ///         the bobbing markers over doors that can be entered.
    ///     </para>
    ///     <para>
    ///         <c>activation</c>: another object shows it. The first game's <c>C3DCheckPoint</c> hides
    ///         itself when passed and un-hides the next one in the chain, so exactly one flag stands lit at
    ///         a time. Which one is a runtime question no static view can answer, so they are placed the way
    ///         every other conditional variant is: all at once, and thinned by the story filter where it
    ///         applies.
    ///     </para>
    /// </remarks>
    [JsonPropertyName("selfShows")]
    public string? SelfShows { get; init; }
}
