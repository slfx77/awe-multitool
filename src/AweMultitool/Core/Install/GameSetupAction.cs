namespace AweMultitool.Core.Install;

/// <summary>Identifies the requested file action independently of its actual or dry-run outcome.</summary>
public enum GameSetupAction
{
    /// <summary>Patches the executable's verified instruction bytes.</summary>
    Patch,

    /// <summary>Writes an embedded launcher or configuration file.</summary>
    Write,

    /// <summary>Installs a caller-supplied wrapper or hook.</summary>
    Install,

    /// <summary>Restores an executable or removes a support file.</summary>
    Restore
}
