using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool;

/// <summary>One selected level's parsed data and unchanged managed walk-grid pixels.</summary>
internal sealed record Gen4LevelRender(
    Gen4LevelEntry Entry,
    LevelDocument Document,
    Gen4WalkGridRender Grid);
