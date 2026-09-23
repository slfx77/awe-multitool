namespace AweMultitool.Core.Formats.Level;

/// <summary>What a reference's value turned out to name.</summary>
public enum GamScriptTargetKind
{
    /// <summary>An entity row in a level's data — the normal, navigable case.</summary>
    Entity,

    /// <summary>
    ///     A class the engine constructs itself, so no <c>.gam</c> row can ever hold the tag. The
    ///     wiring is live at runtime; only the data-side lookup comes up empty.
    /// </summary>
    CodeSpawned,

    /// <summary>
    ///     A suspected engine keyword in <c>default</c>'s family rather than a tag. Unverified: the
    ///     patrol lookup has not been disassembled to confirm it.
    /// </summary>
    Keyword,

    /// <summary>Nothing: a typo, a rename that missed this reference, or cut content.</summary>
    Dangling
}