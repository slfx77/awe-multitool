using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Streams retained tables through the established TSV serializer and shared atomic publication.</summary>
internal sealed class ScriptTableTsvOperation : IExecutableOperation<ScriptTableTsvRequest, bool>
{
    /// <summary>Writes ordered rows off the caller's UI thread without building a complete TSV string.</summary>
    /// <param name="request">The copied output plan and borrowed decoded tables or deferred bounded producer.</param>
    /// <param name="cancellationToken">Cancels between rows, while writing, and before publication.</param>
    /// <returns>True only after publication; cancellation, serialization and I/O failures propagate without replacing existing output.</returns>
    public Task<bool> ExecuteAsync(ScriptTableTsvRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(async () =>
        {
            await ScriptTableExport.WriteTsvAsync(request.OutputPath, request.EnumerateTables(cancellationToken),
                request.Overwrite, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }
}
