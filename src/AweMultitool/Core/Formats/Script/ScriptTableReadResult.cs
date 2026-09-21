namespace AweMultitool.Core.Formats.Script;

/// <summary>A fully decoded table and the fingerprint of the exact raw bytes read with it.</summary>
/// <param name="Table">The complete table, including its original line and byte counts.</param>
/// <param name="Sha256">Lowercase hexadecimal SHA-256 of the original encoded table bytes.</param>
public sealed record ScriptTableReadResult(ScriptTable Table, string Sha256);
