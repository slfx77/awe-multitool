using AweMultitool.Core.Formats.Level;

namespace AweMultitool;

/// <summary>One placed entity in the objects list.</summary>
internal sealed class ScriptObjectRow : ScriptItemRow
{
    /// <summary>Position in the level's object array, which is how links address entities.</summary>
    public required int Index { get; init; }

    /// <summary>The original entity whose ordered properties supply search fields and details.</summary>
    public required GamObject Entity { get; init; }
}
