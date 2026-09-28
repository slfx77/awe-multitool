// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Identifies one measured NPC's model, local scene evidence and engine-default idle.</summary>
/// <param name="Identity">Stable provenance identity retained by cached artwork.</param>
/// <param name="ModelPath">Exact installation-relative model path with forward slashes.</param>
/// <param name="ScenePath">Exact installation-relative scene supplying the unique default NPC declaration.</param>
/// <param name="AnimationFile">Measured sibling filename selected by the verified engine's idle rule.</param>
internal sealed record Gr2NpcIdleProfile(string Identity, string ModelPath, string ScenePath, string AnimationFile);
