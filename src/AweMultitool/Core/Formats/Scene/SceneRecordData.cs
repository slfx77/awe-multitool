using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>The embedded resource's shape.</summary>
public sealed class SceneRecordData
{
    /// <summary>One row per class code and class version.</summary>
    [JsonPropertyName("records")]
    public List<SceneRecordEntry> Records { get; init; } = [];

    /// <summary>Codes whose size is the same whatever their version word reads.</summary>
    [JsonPropertyName("unversioned")]
    public List<SceneRecordEntry> Unversioned { get; init; } = [];

    /// <summary>The camera record's fixed part, by class version.</summary>
    [JsonPropertyName("cameraBases")]
    public List<SceneRecordEntry> CameraBases { get; init; } = [];
}