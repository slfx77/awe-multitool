// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Identifies one measured actor's model, local scene evidence and engine-default idle.</summary>
/// <param name="Identity">Stable provenance identity retained by cached artwork.</param>
/// <param name="ModelPath">Exact installation-relative model path with forward slashes.</param>
/// <param name="ScenePath">Exact installation-relative scene supplying the unique default NPC declaration, or null when
/// the verified executable alone establishes the role.</param>
/// <param name="AnimationFile">Measured sibling filename selected by the verified engine's idle rule.</param>
/// <param name="ExecutableFile">Installation-relative engine filename.</param>
/// <param name="ExecutableLength">Exact measured executable extent.</param>
/// <param name="ExecutableSha256">Complete digest of the measured engine revision.</param>
/// <param name="SceneGeneration">Required scene dialect; unused without scene evidence.</param>
/// <param name="RecordCode">Measured actor class code; unused without scene evidence.</param>
/// <param name="RecordVersion">Measured actor serializer version; unused without scene evidence.</param>
/// <param name="RecordName">Exact authored actor name or model path; the engine's character name without scene evidence.</param>
/// <param name="RecordLength">Required fixed actor extent, or null for the existing variable LCP declaration.</param>
/// <param name="ModelSha256">Exact model revision used instead of LCP's measured anatomy admission.</param>
/// <param name="InitialOutfitFile">Measured sibling selected by the actor's independently verified outfit field, if any.</param>
/// <param name="InitialItemPath">Installation-relative worn item the verified executable attaches when the character is
/// set up with no saved choice, if any. It is never a sibling guess: the engine composes this path itself.</param>
internal sealed record Gr2NpcIdleProfile(string Identity, string ModelPath, string? ScenePath, string AnimationFile,
    string ExecutableFile, int ExecutableLength, string ExecutableSha256,
    Scene.SceneGeneration SceneGeneration, string RecordCode, int RecordVersion, string RecordName,
    int? RecordLength = null, string? ModelSha256 = null, string? InitialOutfitFile = null, string? InitialItemPath = null)
{
    /// <summary>Whether this profile can supply a qualified initial outfit or worn item with its idle.</summary>
    internal bool HasInitialAppearance => InitialOutfitFile is not null || InitialItemPath is not null;
}
