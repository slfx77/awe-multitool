// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Granny;

/// <summary>Identifies one measured actor's model, local scene evidence and engine-default idle.</summary>
/// <param name="Identity">Stable provenance identity retained by cached artwork.</param>
/// <param name="ModelPath">Exact installation-relative model path with forward slashes.</param>
/// <param name="ScenePath">Exact installation-relative scene supplying the unique default NPC declaration.</param>
/// <param name="AnimationFile">Measured sibling filename selected by the verified engine's idle rule.</param>
/// <param name="ExecutableFile">Installation-relative engine filename.</param>
/// <param name="ExecutableLength">Exact measured executable extent.</param>
/// <param name="ExecutableSha256">Complete digest of the measured engine revision.</param>
/// <param name="SceneGeneration">Required scene dialect.</param>
/// <param name="RecordCode">Measured actor class code.</param>
/// <param name="RecordVersion">Measured actor serializer version.</param>
/// <param name="RecordName">Exact authored actor name or model path.</param>
/// <param name="RecordLength">Required fixed actor extent, or null for the existing variable LCP declaration.</param>
/// <param name="ModelSha256">Exact model revision used instead of LCP's measured anatomy admission.</param>
/// <param name="InitialOutfitFile">Measured sibling selected by the actor's independently verified outfit field, if any.</param>
internal sealed record Gr2NpcIdleProfile(string Identity, string ModelPath, string ScenePath, string AnimationFile,
    string ExecutableFile, int ExecutableLength, string ExecutableSha256,
    Scene.SceneGeneration SceneGeneration, string RecordCode, int RecordVersion, string RecordName,
    int? RecordLength = null, string? ModelSha256 = null, string? InitialOutfitFile = null);
