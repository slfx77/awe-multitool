using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Level;

/// <summary>An immutable authored animation tag and file association recovered from one executable call site.</summary>
/// <param name="Tag">The exact engine registration key, independent of normalized clip names.</param>
/// <param name="File">The source filename pushed by that registration.</param>
/// <param name="Site">Virtual address of the filename push in the catalog's executable revision.</param>
/// <param name="Function">Virtual address of the owning constructor or independently identified function.</param>
/// <param name="Verified">Whether this exact association has been independently checked in that executable.</param>
public sealed record GamAnimationRegistration(
    [property: JsonPropertyName("tag")] string Tag,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("site")] string Site,
    [property: JsonPropertyName("function")] string Function,
    [property: JsonPropertyName("verified")] bool Verified = false);
