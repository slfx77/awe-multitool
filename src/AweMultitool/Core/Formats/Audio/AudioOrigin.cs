using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>Where a sound came from, which decides how its bytes are obtained.</summary>
public enum AudioOrigin
{
    /// <summary>A <c>Wave</c> chunk the container's directory still lists.</summary>
    LiveChunk,

    /// <summary>Carved out of a container's free space; see <see cref="OmtCarver" />.</summary>
    Recovered,

    /// <summary>A standalone RIFF WAVE file shipped outside a container.</summary>
    LooseFile
}