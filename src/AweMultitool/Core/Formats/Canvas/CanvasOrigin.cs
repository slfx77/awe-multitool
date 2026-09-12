using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Where a canvas came from, which decides how its bytes are obtained.</summary>
public enum CanvasOrigin
{
    /// <summary>A <c>Canv</c> chunk the container's directory still lists.</summary>
    LiveChunk,

    /// <summary>Carved out of a container's free space; see <see cref="OmtCarver" />.</summary>
    Recovered,

    /// <summary>A standalone image file shipped beside the containers.</summary>
    LooseFile
}