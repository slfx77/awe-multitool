namespace AweMultitool.Core.Media;

/// <summary>Shares audio filename hints between file browsing and opt-in audio discovery without invoking readers or codecs.</summary>
internal static class AudioCandidateFormats
{
    private static readonly string[] Extensions =
        [".wav", ".wave", ".ogg", ".mp3", ".flac", ".aif", ".aiff", ".wma", ".aac", ".m4a"];

    /// <summary>Recognizes the existing Files audio suffix policy without claiming that any decoder accepts the bytes.</summary>
    /// <param name="path">The original filename or pathname; no filesystem access occurs.</param>
    /// <returns>Whether the case-insensitive suffix supplies an audio hint.</returns>
    public static bool IsAudioPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Identifies hints eligible for deferred decoding while preserving WAVE-specific validation.</summary>
    /// <param name="path">The original loose pathname; WAVE suffixes remain on their established reader path.</param>
    /// <returns>Whether the audio suffix is neither .wav nor .wave.</returns>
    public static bool IsEncodedCandidatePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var extension = Path.GetExtension(path);
        return !extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) &&
               !extension.Equals(".wave", StringComparison.OrdinalIgnoreCase) &&
               Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }
}
