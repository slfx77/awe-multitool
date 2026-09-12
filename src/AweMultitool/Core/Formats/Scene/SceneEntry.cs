namespace AweMultitool.Core.Formats.Scene;

/// <summary>One scene file found under an install, with the art store it draws from.</summary>
public sealed class SceneEntry
{
    /// <summary>Full path to the scene file.</summary>
    public required string Path { get; init; }

    /// <summary>File name without its extension, e.g. <c>bbmga01</c>.</summary>
    public required string Stem { get; init; }

    /// <summary>The scene's path below the install, which is how a chapter index names it.</summary>
    public required string RelativePath { get; init; }

    public required SceneGeneration Generation { get; init; }

    /// <summary>
    ///     The sibling <c>Sceneart/&lt;stem&gt;.omt</c> a generation-2 scene resolves its canvas names
    ///     against, or <see langword="null" /> for generation 3, whose bodies carry a loose path each.
    /// </summary>
    public string? ArtContainer { get; init; }
}