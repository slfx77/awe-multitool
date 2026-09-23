using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Audio;

/// <summary>
///     What a sound declares, read once at scan time so a browser need not re-parse to sort or filter.
/// </summary>
/// <param name="LoopCount">Loop regions the <c>smpl</c> chunk declares; 50 sounds in this game carry one.</param>
/// <param name="CanLoopSeamlessly">Whether <see cref="WaveLoopRenderer" /> can splice this sound.</param>
public sealed record AudioInfo(
    WaveFormat Format,
    TimeSpan Duration,
    int FrameCount,
    int LoopCount,
    int CueCount,
    bool CanLoopSeamlessly)
{
    /// <summary>Header-derived timing for display, including a known zero; null means timing is unavailable or inconsistent.</summary>
    /// <remarks>Populated during the existing scan. This does not replace <see cref="Duration"/> or add a serialized field.</remarks>
    [JsonIgnore]
    public TimeSpan? DisplayDuration { get; init; }
}
