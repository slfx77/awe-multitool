namespace AweMultitool.Core.Formats.Level;

/// <summary>What to include when assembling a level.</summary>
public sealed record LevelAssemblyOptions
{
    /// <summary>Draw the <c>BLOCKING_*</c> volumes the engine never renders.</summary>
    public bool IncludeCollision { get; init; }

    /// <summary>Place the world sprites the <c>.gam</c> declares — tree canopies, pickups, arrows.</summary>
    public bool IncludeSprites { get; init; } = true;

    /// <summary>
    ///     Also place the editor icons carried by logic objects (patrol points, cameras, triggers),
    ///     and the props whose class hides them at spawn until a script reveals them — the "?"
    ///     placeholder quest items and the like. Useful for inspecting a level's scripting, but none
    ///     of it was ever visible in the game.
    /// </summary>
    public bool IncludeEditorIcons { get; init; }

    /// <summary>
    ///     Place the 3D bodies of entities — the phone booth, doors, rocks, trash cans, characters.
    ///     These come from properties when the object carries them (<c>OmtDatabase</c>/<c>OmtIndex</c>,
    ///     <c>ASEFile</c>) and from the class table recovered from <c>Neutron.exe</c> otherwise.
    /// </summary>
    public bool IncludeEntityMeshes { get; init; } = true;

    /// <summary>Add the sky container the level's loader picks.</summary>
    public bool IncludeSky { get; init; } = true;

    /// <summary>
    ///     Story progress to filter entities by, or <see langword="null" /> to place everything.
    /// </summary>
    /// <remarks>
    ///     The game runs one story counter, the <c>scene</c> task's level, rising 1–550 across the
    ///     whole game; picking up a scooter part, for instance, moves it from 100 to 108. Each entity
    ///     gates itself on that number, and the semantics come from the decompiled check at
    ///     <c>0x40e340</c> in <c>Neutron.exe</c>: an <c>ExactLevel</c> other than −1 shows the object
    ///     at exactly that value; otherwise a <c>RequiredLevel</c> of −1 leaves visibility to
    ///     <c>InitiallyVisible</c>, and anything else shows the object from <c>RequiredLevel</c> up to
    ///     (exclusively) <c>RemoveLevel</c>, where −1 means never removed.
    /// </remarks>
    public int? StoryProgress { get; init; }
}