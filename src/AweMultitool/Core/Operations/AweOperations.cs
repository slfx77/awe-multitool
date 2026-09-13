using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Composes stateless shared processing for both application entry points.</summary>
internal static class AweOperations
{
    private const string OriginalAssetExportId = "asset.export-original";
    private static readonly CapabilityRegistry Registry = CreateRegistry();

    /// <summary>Executes original-byte export without retaining application sources or linking preview cancellation.</summary>
    /// <param name="request">The planned output and borrowed source; the caller retains its source owner until completion.</param>
    /// <param name="cancellationToken">The independent export job cancellation token.</param>
    /// <returns>The shared operation's committed destination, byte length and original-payload hash.</returns>
    internal static Task<OriginalAssetExportResult> ExportOriginalAsync(OriginalAssetExportRequest request,
        CancellationToken cancellationToken = default) =>
        Registry.ExecuteAsync<OriginalAssetExportRequest, OriginalAssetExportResult>(
            OriginalAssetExportId, request, cancellationToken);

    /// <summary>Registers the implemented portable exporter once, before either entry point uses it.</summary>
    /// <returns>A private registry that remains unchanged while export jobs run.</returns>
    private static CapabilityRegistry CreateRegistry()
    {
        var registry = new CapabilityRegistry();
        registry.Register<OriginalAssetExportRequest, OriginalAssetExportResult>(
            new OperationCapability(OriginalAssetExportId, "Archive.Export", ["asset"],
                ["windows", "linux", "macos"], []),
            new OriginalAssetExportOperation());
        return registry;
    }
}
