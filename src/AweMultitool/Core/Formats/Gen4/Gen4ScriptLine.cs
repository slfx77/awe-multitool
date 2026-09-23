namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One line of a generation-4 script.</summary>
public sealed record Gen4ScriptLine(string Raw, string? Verb, IReadOnlyList<string> Tokens, bool IsLabel);