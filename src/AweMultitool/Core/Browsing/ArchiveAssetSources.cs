namespace AweMultitool.Core.Browsing;

/// <summary>Opens application-owned archive readers behind one catalog used by native and CLI workflows.</summary>
public static class ArchiveAssetSources
{
    /// <summary>Opens a supported container or disc catalog without extracting payloads.</summary>
    /// <param name="path">The selected container or disc image; extension matching is case-insensitive.</param>
    /// <param name="cancellationToken">Cancels admission and supported directory scans.</param>
    /// <returns>A caller-owned source that must remain retained until its consumers have retired.</returns>
    /// <exception cref="InvalidDataException">Required source metadata is malformed.</exception>
    /// <exception cref="NotSupportedException">The source revision or required archive metadata is unsupported.</exception>
    /// <exception cref="IOException">Source files cannot be read consistently.</exception>
    public static IArchiveAssetSource Open(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".omt" => new OmtAssetSource(path, cancellationToken),
            ".iso" or ".bin" or ".img" or ".cue" => new DiscImageAssetSource(path, cancellationToken),
            _ => new InstallShieldAssetSource(path, cancellationToken)
        };
    }
}
