namespace AweMultitool;

/// <summary>What a geometry container actually is.</summary>
public enum ContainerKind
{
    /// <summary>A place, paired with a <c>.gam</c> that positions everything in it.</summary>
    Level,

    /// <summary>
    ///     One prop out of an art kit. A container without a <c>.gam</c> is not a scene: each of its
    ///     shapes is modeled about its own origin and placed independently by whichever entity uses
    ///     it, so drawing them together stacks unrelated props on top of each other.
    /// </summary>
    Prop,

    /// <summary>A sky container, drawn around the camera rather than standing in the world.</summary>
    Sky
}
