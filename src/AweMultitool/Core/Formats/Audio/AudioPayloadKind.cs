namespace AweMultitool.Core.Formats.Audio;

/// <summary>Distinguishes the established WAVE path from a loose file awaiting media-decoder admission.</summary>
public enum AudioPayloadKind
{
    /// <summary>A WAVE occurrence whose metadata must pass the existing WAVE reader before preview.</summary>
    Wave,

    /// <summary>A loose audio filename hint; format, tracks and duration remain unverified until preview admission.</summary>
    EncodedCandidate
}
