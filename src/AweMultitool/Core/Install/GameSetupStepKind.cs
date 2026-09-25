namespace AweMultitool.Core.Install;

/// <summary>Distinguishes completed file decisions from optional-component notices.</summary>
public enum GameSetupStepKind
{
    /// <summary>A file action completed or deliberately left a file unchanged.</summary>
    File,

    /// <summary>The full setup did not find a wrapper and the caller supplied none.</summary>
    MissingWrapper,

    /// <summary>The full setup did not find a hook and the caller supplied none.</summary>
    MissingHook
}
