using AweMultitool.Core.Formats.Audio;

namespace AweMultitool;

/// <summary>A container or the loose-file group, which expands to show its sounds.</summary>
public sealed class AudioContainerRow : ContainerRow
{
    public required AudioSource Source { get; init; }

    /// <summary>
    ///     Built on first expansion, because recovering a container's free space is far more expensive
    ///     than reading its directory and most containers are never opened.
    /// </summary>
    internal List<ListRow>? CachedChildren { get; set; }

    public override int ChildCount => Source.Live.Count;
}

/// <summary>One sound, whether live, loose or recovered.</summary>
public sealed class AudioEntryRow : ListRow
{
    public required AudioRef Reference { get; init; }

    public override bool IsChildEntry => true;

    public override string Badge =>
        Reference.Origin switch
        {
            AudioOrigin.Recovered => "recovered",
            AudioOrigin.LooseFile => "loose",
            _ => ""
        };

    /// <summary>Summary line for the list: format and duration, or why neither is known.</summary>
    public static string Describe(AudioRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        if (reference.Info is not { } info)
        {
            return "unreadable";
        }

        var loop = info.LoopCount > 0 ? ", loops" : "";
        return $"{info.Format.Describe()}, {info.Duration.TotalSeconds:F2}s{loop}";
    }
}