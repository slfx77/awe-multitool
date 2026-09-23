namespace AweMultitool.Core.Formats.Audio;

/// <summary>One <c>smpl</c> loop region, in sample frames.</summary>
public readonly record struct WaveLoop(int Start, int End, int Type, int PlayCount)
{
    /// <summary>Zero means "loop forever", which is how every looping cue in this game is authored.</summary>
    public bool IsInfinite => PlayCount == 0;
}