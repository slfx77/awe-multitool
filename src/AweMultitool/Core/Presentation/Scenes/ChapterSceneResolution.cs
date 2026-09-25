// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Presentation.Scenes;

/// <summary>Retains one authored chapter row and its conservative navigation result without changing source content.</summary>
/// <param name="Entry">The exact original parsed row, including its path and start marker.</param>
/// <param name="Scene">The unique original scene occurrence, or null for an unresolved row.</param>
/// <param name="StateKey">The application resource suffix describing resolution.</param>
/// <param name="MatchCount">The number of candidates at the selected resolution scope.</param>
internal sealed record ChapterSceneResolution(ChapterScene Entry, SceneEntry? Scene, string StateKey, int MatchCount);
