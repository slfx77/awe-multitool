using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>One row of the table: which engine class owns a mesh, and which skin it wears.</summary>
public sealed class AseClassEntry
{
    /// <summary>The <c>.ASE</c> file name, in the case the disc uses.</summary>
    [JsonPropertyName("ase")]
    public string Ase { get; init; } = "";

    /// <summary>The C++ class that loads it, e.g. <c>C3DCarl</c>. Empty for unreferenced files.</summary>
    [JsonPropertyName("class")]
    public string Class { get; init; } = "";

    /// <summary>The PNG in <c>DATA1/png</c> the class binds, or empty.</summary>
    [JsonPropertyName("texture")]
    public string Texture { get; init; } = "";

    /// <summary>Where the row came from: <c>exe</c>, <c>gam</c>, or <c>orphan</c>.</summary>
    [JsonPropertyName("source")]
    public string Source { get; init; } = "";
}