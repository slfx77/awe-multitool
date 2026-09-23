namespace AweMultitool.Core.Formats.Audio;

/// <summary>One <c>cue </c> marker, in sample frames, with its <c>adtl</c> label when present.</summary>
public readonly record struct WaveCue(int Id, int Position, string Label);