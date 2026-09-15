using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one resolved voice for immutable playback preparation or original-byte export.</summary>
/// <param name="Candidate">The exact original identity, length and digest selected by the dialogue resolver.</param>
/// <param name="Destination">An explicitly planned export path, or null for an independently owned preview file.</param>
internal sealed record DialogueAudioRequest(DialogueAudioCandidate Candidate, string? Destination = null);
