namespace AweMultitool.Core.Formats.Scene;

/// <summary>One scene listed in a chapter index.</summary>
public sealed class ChapterScene
{
    /// <summary>
    ///     The scene's path below the install, e.g. <c>Scenes\SBHouse\SBSink.sb4</c>, with the
    ///     start-scene marker removed.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    ///     Whether this is the chapter's start scene. Marked twice over: a <c>u16</c> flag of 1 and a
    ///     <c>*</c> in front of the path, which agree in every entry of every chapter.
    /// </summary>
    public required bool IsStart { get; init; }
}