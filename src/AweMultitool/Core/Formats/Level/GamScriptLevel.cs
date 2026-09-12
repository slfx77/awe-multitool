namespace AweMultitool.Core.Formats.Level;

/// <summary>One parsed <c>.gam</c> in a <see cref="GamScriptCatalog" />.</summary>
public sealed class GamScriptLevel
{
    public required string Path { get; init; }

    /// <summary>File name with extension, e.g. <c>Level1.gam</c>.</summary>
    public required string FileName { get; init; }

    /// <summary>File name without extension, e.g. <c>Level1</c>.</summary>
    public required string Stem { get; init; }

    /// <summary>
    ///     The containing directory. Levels sharing it belong to the same install, which is what
    ///     resolution prefers when a scanned root spans more than one game.
    /// </summary>
    public required string DirectoryPath { get; init; }

    public required GamLevel Level { get; init; }
}