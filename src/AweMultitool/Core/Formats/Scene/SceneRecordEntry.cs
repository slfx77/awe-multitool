using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>One row of the record-size table.</summary>
public sealed class SceneRecordEntry
{
    /// <summary>The class code as the engine names it, e.g. <c>2DOB</c>. Absent for a camera row.</summary>
    [JsonPropertyName("code")]
    public string Code { get; init; } = "";

    /// <summary>The class version this size applies to. Absent on an unversioned row.</summary>
    [JsonPropertyName("version")]
    public int Version { get; init; } = -1;

    /// <summary>The record's length in bytes, including its tag and version word.</summary>
    [JsonPropertyName("size")]
    public int Size { get; init; }
}