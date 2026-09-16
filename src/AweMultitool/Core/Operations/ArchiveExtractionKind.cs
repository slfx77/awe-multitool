namespace AweMultitool.Core.Operations;

/// <summary>The detected archive family, independent of presentation strings.</summary>
internal enum ArchiveExtractionKind
{
    /// <summary>An ISO9660 disc or its supported raw-sector or cue representation.</summary>
    Disc,
    /// <summary>An InstallShield header and its associated data volumes.</summary>
    Cabinet,
    /// <summary>An OMT object database with its authored ordered chunk directory.</summary>
    Omt
}
