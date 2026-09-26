using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Browsing;

/// <summary>Adapts archive identity and output planning to the shared original-asset export operation.</summary>
public static class ArchiveExportService
{
    /// <summary>Exports an explicitly captured record without overwriting existing or case-equivalent files.</summary>
    /// <param name="source">The borrowed archive source whose caller retains its lease until this operation finishes.</param>
    /// <param name="reference">The exact catalog record, including its original duplicate-name identity.</param>
    /// <param name="outputRoot">The destination directory below which the already planned relative name is written.</param>
    /// <param name="cancellationToken">Export cancellation independent of later preview or source changes.</param>
    /// <returns>The existing application result shape, including authored path and original-payload SHA256.</returns>
    /// <remarks>Malformed negative sizes retain the source's unsupported-range error, now before destination
    /// validation or directory creation. Previously opening the source discovered this after destination checks;
    /// the early rejection avoids passing an invalid length into the shared operation contract.</remarks>
    /// <exception cref="NotSupportedException">The selected archive entry has an unsupported range or encoding.</exception>
    /// <exception cref="IOException">Reading, output validation, copying, publication, or cleanup fails.</exception>
    /// <exception cref="OperationCanceledException">The independent export job is canceled before publication.</exception>
    public static Task<ArchiveExportResult> ExportAsync(IArchiveAssetSource source,
        AssetReference reference, string outputRoot, CancellationToken cancellationToken = default) =>
        ExportAsync(AssetBrowserCatalog.FromArchive(source), reference, outputRoot, cancellationToken);

    /// <summary>Streams one original folder file or archive record through the existing shared exporter.</summary>
    /// <param name="source">The borrowed catalog retained with its source lease until export finishes.</param>
    /// <param name="reference">The exact catalog identity, independent of its safe output filename.</param>
    /// <param name="outputRoot">The destination under which the complete catalog's planned relative path is published.</param>
    /// <param name="cancellationToken">The job token, independent of source replacement and preview retirement.</param>
    /// <returns>The unchanged result shape with original path, output path, length and original-byte SHA-256.</returns>
    /// <exception cref="IOException">Input length changed, existing output is protected, or reading/publication fails.</exception>
    /// <exception cref="OperationCanceledException">The independent export job is canceled before publication.</exception>
    public static async Task<ArchiveExportResult> ExportAsync(AssetBrowserCatalog source,
        AssetReference reference, string outputRoot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = source.GetEntry(reference);
        if (entry.Length < 0)
            throw new NotSupportedException("The entry exceeds the 256 MiB stored/decoded read limit or has an invalid range.");
        var result = await AweOperations.ExportOriginalAsync(
            new OriginalAssetExportRequest(source.Source, entry.Reference, entry.Length, entry.ExportPath, outputRoot),
            cancellationToken).ConfigureAwait(false);
        return new ArchiveExportResult(result.Reference.Path, entry.OriginalPath, result.OutputPath,
            result.Length, result.Sha256);
    }
}
