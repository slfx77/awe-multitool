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

    /// <summary>Opens a retained container handle or returns the stateless loose-file source.</summary>
    /// <returns>A texture source; an OMT source must be disposed after its admitted consumers finish.</returns>
    /// <remarks>
    /// Opening does not load the container or refresh <see cref="Live"/>. Read directory metadata from
    /// the opened OMT source before using offsets when the pathname may have changed since scanning.
    /// </remarks>
    public ITextureSource Open()
    {
        return IsLooseFiles ? LooseTextureSource.Instance : OmtTextureSource.Open(Path);
    }
}