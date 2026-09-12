namespace AweMultitool.Core.Formats.Canvas;

/// <summary>One node in a browser's source list: a container, or the loose-file group.</summary>
public sealed record CanvasSource
{
    /// <summary>The container's path; empty for the loose-file group.</summary>
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    public required bool IsLooseFiles { get; init; }

    /// <summary>Canvases the directory lists, or the loose files. Never includes recovered ones.</summary>
    public required IReadOnlyList<CanvasRef> Live { get; init; }

    /// <summary>
    ///     Opens whatever backs this source, reading a container once.
    /// </summary>
    /// <remarks>
    ///     This is what lets a caller stop branching on <see cref="IsLooseFiles" />: the loose group has
    ///     no bytes to read and the container has, and both answer the same two questions afterwards.
    /// </remarks>
    public ITextureSource Open()
    {
        return IsLooseFiles ? LooseTextureSource.Instance : OmtTextureSource.Open(Path);
    }
}