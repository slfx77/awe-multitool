namespace AweMultitool.Core.Browsing;

/// <summary>Opens application-owned archive readers behind one catalog used by native and CLI workflows.</summary>
public static class ArchiveAssetSources
{
    /// <summary>Opens an OMT container or the established InstallShield header/volume set without extracting payloads.</summary>
    /// <param name="path">The selected original container; OMT names are matched case-insensitively.</param>
    /// <param name="cancellationToken">Cancels admission and the OMT directory scan.</param>
    /// <returns>A caller-owned source that must remain retained until its consumers have retired.</returns>
    /// <exception cref="InvalidDataException">Required source metadata is malformed.</exception>
    /// <exception cref="NotSupportedException">The source revision or required archive metadata is unsupported.</exception>
    /// <exception cref="IOException">Source files cannot be read consistently.</exception>
    public static IArchiveAssetSource Open(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        return Path.GetExtension(path).Equals(".omt", StringComparison.OrdinalIgnoreCase)
            ? new OmtAssetSource(path, cancellationToken)
            : new InstallShieldAssetSource(path);
    }
}
