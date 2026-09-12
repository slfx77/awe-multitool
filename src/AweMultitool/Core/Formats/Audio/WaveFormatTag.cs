namespace AweMultitool.Core.Formats.Audio;

/// <summary>Known <c>wFormatTag</c> values; the corpus uses only PCM and one MPEG Layer-3.</summary>
public enum WaveFormatTag
{
    Unknown = 0,
    Pcm = 0x0001,
    MsAdpcm = 0x0002,
    IeeeFloat = 0x0003,
    ALaw = 0x0006,
    MuLaw = 0x0007,
    ImaAdpcm = 0x0011,
    MpegLayer3 = 0x0055,
    Extensible = 0xFFFE
}