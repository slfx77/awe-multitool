// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns one original clip identity and the exactly bound source tracks, without resampling.</summary>
internal sealed class Gr2RetainedClip
{
    /// <summary>Snapshots matched tracks while preserving source clip order and authored timing.</summary>
    /// <param name="sourceClipIndex">The original clip ordinal, independent of its possibly repeated name.</param>
    /// <param name="source">The original diagnostic source location.</param>
    /// <param name="name">The exact optional source name.</param>
    /// <param name="duration">The original duration, not a derived knot extent.</param>
    /// <param name="timeStep">The original sampling hint, retained but never used to replace controls.</param>
    /// <param name="tracks">Exactly matched tracks, including empty and duplicate bindings.</param>
    /// <param name="groups">All matched group identities and flags, including groups with no bound tracks.</param>
    internal Gr2RetainedClip(int sourceClipIndex, string source, string? name, float duration, float timeStep,
        IEnumerable<Gr2RetainedTrack> tracks, IEnumerable<Gr2RetainedGroup> groups)
    {
        SourceClipIndex = sourceClipIndex;
        Source = source;
        Name = name;
        Duration = duration;
        TimeStep = timeStep;
        Tracks = Array.AsReadOnly(tracks.ToArray());
        Groups = Array.AsReadOnly(groups.ToArray());
    }

    /// <summary>The exact original clip ordinal.</summary>
    internal int SourceClipIndex { get; }
    /// <summary>The original diagnostic identity without a retained source tree.</summary>
    internal string Source { get; }
    /// <summary>The authored clip name, including null and duplicate names.</summary>
    internal string? Name { get; }
    /// <summary>The authored playback duration.</summary>
    internal float Duration { get; }
    /// <summary>The original time-step hint, independent of retained curve knots.</summary>
    internal float TimeStep { get; }
    /// <summary>Matched source tracks; missing bones retain rest, while matched empty curves supply identity.</summary>
    internal IReadOnlyList<Gr2RetainedTrack> Tracks { get; }
    /// <summary>Original matching groups; their controller policy is not inferred from bound tracks or placement equality.</summary>
    internal IReadOnlyList<Gr2RetainedGroup> Groups { get; }
}
