using AweMultitool.Core.Formats.Archives;

namespace AweMultitool.Core.Operations;

/// <summary>Captures an independent archive extraction with legacy naming and overwrite policy.</summary>
/// <remarks>The operation owns opened source streams. Observers run synchronously on its execution thread,
/// may cancel or throw, and must marshal native presentation updates themselves.</remarks>
internal sealed class ArchiveExtractionRequest
{
    /// <summary>Retains the exact requested paths and optional presentation observers.</summary>
    /// <param name="input">The source path; detection keeps the existing disc, cabinet, then OMT precedence.</param>
    /// <param name="output">The output root; original archive path sanitization is applied per item.</param>
    /// <param name="catalogOpened">Called after parsing and before extraction, preserving disc listing order.</param>
    /// <param name="itemWritten">Called after a cabinet or OMT item commits, with its output name and exact byte count.</param>
    internal ArchiveExtractionRequest(string input, string output,
        Action<ArchiveExtractionCatalog>? catalogOpened = null, Action<ArchiveEntry, long>? itemWritten = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        Input = input;
        Output = output;
        CatalogOpened = catalogOpened;
        ItemWritten = itemWritten;
    }

    /// <summary>The captured source path, never replaced by a later browser selection.</summary>
    internal string Input { get; }
    /// <summary>The caller's destination root.</summary>
    internal string Output { get; }
    /// <summary>A synchronous source-catalog observer, or null.</summary>
    internal Action<ArchiveExtractionCatalog>? CatalogOpened { get; }
    /// <summary>A synchronous cabinet/OMT completion observer, or null; disc listing remains a catalog observation.</summary>
    internal Action<ArchiveEntry, long>? ItemWritten { get; }
}
