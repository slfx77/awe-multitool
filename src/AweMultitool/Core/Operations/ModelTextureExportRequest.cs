using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one prepared model texture and the existing relative, ordinal-bearing output policy.</summary>
internal sealed record ModelTextureExportRequest
{
    /// <summary>Captures an existing application texture without changing its source ordinal or encoded memory.</summary>
    internal ModelTextureExportRequest(GrannyTextureExportItem item, string outputRoot, string relativeSource)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item; Ordinal = item.Ordinal; SourceName = item.SourceName;
        OutputRoot = outputRoot; RelativeSource = relativeSource;
    }

    /// <summary>Retains an immutable prepared Shared image; byte copying occurs per item on the export worker.</summary>
    internal ModelTextureExportRequest(SceneImage image, int ordinal, string outputRoot, string relativeSource)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ordinal);
        Image = image; Ordinal = ordinal; SourceName = image.Name;
        OutputRoot = outputRoot; RelativeSource = relativeSource;
    }

    internal GrannyTextureExportItem? Item { get; }
    internal SceneImage? Image { get; }
    internal int Ordinal { get; }
    internal string? SourceName { get; }
    internal string OutputRoot { get; }
    internal string RelativeSource { get; }
}
