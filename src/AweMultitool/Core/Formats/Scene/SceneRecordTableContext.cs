using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>Source-generated serialisation for the record-size table.</summary>
[JsonSerializable(typeof(SceneRecordData))]
internal sealed partial class SceneRecordTableContext : JsonSerializerContext;