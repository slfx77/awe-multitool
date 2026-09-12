using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Source-generated serialisation for the class table.
/// </summary>
/// <remarks>
///     The project disables reflection-based serialisation so the CLI stays trim-friendly, so the
///     resource needs a generated contract rather than the convenience overload.
/// </remarks>
[JsonSerializable(typeof(List<AseClassEntry>))]
internal sealed partial class AseClassTableContext : JsonSerializerContext;