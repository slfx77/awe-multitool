namespace AweMultitool.Core.Formats.Script;

/// <summary>Which of the two shapes a decoded table holds.</summary>
public enum ScriptTableKind
{
    /// <summary>Gameplay commands, one verb per line.</summary>
    Script = 0,

    /// <summary>A conversation table whose first row names its own columns.</summary>
    Dialogue = 1
}