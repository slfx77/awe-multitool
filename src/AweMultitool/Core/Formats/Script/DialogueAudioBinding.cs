using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Core.Formats.Script;

/// <summary>Whether a source dialogue identity has one verified file, no file, or conflicting files.</summary>
public enum DialogueAudioStatus { Matched, Missing, Ambiguous, Unsupported }

/// <summary>One original audio file, including content identity for detecting changes before playback/export.</summary>
public sealed record DialogueAudioCandidate(AudioRef Audio, string Sha256);

/// <summary>A source line and its complete resolution result; no candidate is silently preferred.</summary>
public sealed record DialogueAudioBinding(
    int LineIndex, string Id, string Scene, string Conversation, string Thread, string Nest,
    string Speaker, string Text, string? ExpectedPath, DialogueAudioStatus Status, string Reason,
    IReadOnlyList<DialogueAudioCandidate> Candidates);

/// <summary>Results are scoped to one original table and its containing install, never a global basename index.</summary>
public sealed record DialogueAudioReport(
    string Profile, string SourceRoot, string TablePath, string TableSha256,
    IReadOnlyList<DialogueAudioBinding> Rows);
