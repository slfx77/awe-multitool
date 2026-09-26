namespace AweMultitool.Core.Browsing;

/// <summary>Archive families interpreted by AWE's catalog adapters.</summary>
public enum ArchiveSourceKind
{
    /// <summary>An InstallShield header and its numbered archive volumes.</summary>
    InstallShield,
    /// <summary>An OMT container with typed, occurrence-preserving chunks.</summary>
    Omt,
    /// <summary>An ISO9660 filesystem in a supported cooked or raw-sector disc image.</summary>
    DiscImage
}
