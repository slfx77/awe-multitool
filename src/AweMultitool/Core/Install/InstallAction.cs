namespace AweMultitool.Core.Install;

/// <summary>What a repair step did to one file. Every step reports in these terms.</summary>
public enum InstallAction
{
    /// <summary>The step wrote the file.</summary>
    Applied,

    /// <summary>The file was already in the wanted state, so nothing was written.</summary>
    AlreadyApplied,

    /// <summary>The step had nothing to act on, or deliberately left an existing file alone.</summary>
    Skipped,

    /// <summary>The step deleted the file.</summary>
    Removed
}