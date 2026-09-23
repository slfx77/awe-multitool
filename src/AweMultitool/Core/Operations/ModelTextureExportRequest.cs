using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one prepared model texture and the existing relative, ordinal-bearing output policy.</summary>
/// <param name="Item">The captured texture occurrence; its encoded memory is borrowed until execution completes.</param>
/// <param name="OutputRoot">The chosen output root.</param>
/// <param name="RelativeSource">The captured source model's relative identity, independent of later UI selection.</param>
internal sealed record ModelTextureExportRequest(GrannyTextureExportItem Item, string OutputRoot, string RelativeSource);
