namespace AweMultitool.Core.Browsing;

/// <summary>Records the identity, destination, and exact original payload hash of one completed raw export.</summary>
/// <param name="Identity">The source's unique record-relative identity.</param>
/// <param name="OriginalPath">The authored cabinet path, including duplicate names.</param>
/// <param name="OutputPath">The committed physical destination.</param>
/// <param name="Length">The number of original decoded bytes written.</param>
/// <param name="Sha256">The lowercase SHA-256 of those bytes.</param>
public sealed record CabinetExportResult(string Identity, string OriginalPath, string OutputPath, long Length, string Sha256);
