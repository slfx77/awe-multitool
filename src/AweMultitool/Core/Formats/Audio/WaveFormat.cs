namespace AweMultitool.Core.Formats.Audio;

/// <summary>The <c>fmt </c> chunk.</summary>
public readonly record struct WaveFormat(
    WaveFormatTag Tag,
    int Channels,
    int SampleRate,
    int ByteRate,
    int BlockAlign,
    int BitsPerSample)
{
    /// <summary>True when the payload is plain interleaved PCM that any player can render.</summary>
    public bool IsPcm => Tag == WaveFormatTag.Pcm;

    public string Describe()
    {
        return $"{SampleRate} Hz {Channels}ch " +
               (BitsPerSample > 0 ? $"{BitsPerSample}-bit " : "") +
               (Tag == WaveFormatTag.Unknown ? "tag ?" : Tag.ToString());
    }
}