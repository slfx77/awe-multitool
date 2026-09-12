namespace AweMultitool.Core.Install;

/// <summary>How an executable compares against the two hashes known for it.</summary>
public enum CdCheckState
{
    /// <summary>The executable is not in the game directory.</summary>
    Missing,

    /// <summary>Byte-for-byte the retail executable, ready to patch.</summary>
    Original,

    /// <summary>Already carries the patch.</summary>
    Patched,

    /// <summary>Neither hash matches, so this is a build that has never been measured.</summary>
    Unknown
}