namespace AweMultitool.Core.Formats.Audio;

/// <summary>One node in a browser's source list: a container, or the loose-file group.</summary>
public sealed record AudioSource
{
    /// <summary>The container's path; empty for the loose-file group.</summary>
    public required string Path { get; init; }

    public required string DisplayName { get; init; }

    public required bool IsLooseFiles { get; init; }

    /// <summary>Sounds the container directory lists, or the loose files. Never includes recoveries.</summary>
    public required IReadOnlyList<AudioRef> Live { get; init; }

    /// <summary>Total playing time of <see cref="Live" />.</summary>
    public TimeSpan Duration { get; init; }
}