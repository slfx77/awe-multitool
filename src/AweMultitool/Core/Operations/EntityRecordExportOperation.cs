using System.Text;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Publishes generation-4 metadata through Shared's staged output owner.</summary>
internal sealed class EntityRecordExportOperation : IExecutableOperation<EntityRecordExportRequest, bool>
{
    /// <summary>Serializes a retained document off the UI thread and publishes the completed output.</summary>
    /// <param name="request">The borrowed parsed document and captured destination.</param>
    /// <param name="cancellationToken">Cancels generation, flushing and publication.</param>
    /// <returns>True after publication; cancellation and serialization/write failures propagate.</returns>
    public Task<bool> ExecuteAsync(EntityRecordExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => WriteAsync(request, cancellationToken), cancellationToken);

    /// <summary>Executes the identical staged export for synchronous CLI callers.</summary>
    /// <param name="request">The parsed input and exact output path.</param>
    /// <param name="cancellationToken">Cancels before publication, retaining any existing destination.</param>
    /// <returns>True after the output commits; failures propagate to the caller's reporting policy.</returns>
    public static bool Execute(EntityRecordExportRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(request, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Streams the selected representation and replaces the destination only when generation succeeds.</summary>
    /// <param name="request">The retained immutable document and output plan.</param>
    /// <param name="cancellationToken">Cancellation through the final publication boundary.</param>
    /// <returns>True after replacement, without checking cancellation after a committed output.</returns>
    private static async Task<bool> WriteAsync(EntityRecordExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        await StagedStreamExport.WriteGeneratedAsync(request.Destination,
            (output, token) => SerializeAsync(request, output, token), overwrite: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Preserves UTF-8 without a BOM, field order and the established text line endings.</summary>
    /// <param name="request">The level, definition or script selected for export.</param>
    /// <param name="output">The borrowed staging stream, left open.</param>
    /// <param name="cancellationToken">Cancels between rows/properties and during buffered writes.</param>
    /// <returns>Completion when all serialized bytes reach the staging stream.</returns>
    private static async Task SerializeAsync(EntityRecordExportRequest request, Stream output, CancellationToken cancellationToken)
    {
        if (request.Level is { } level && request.AsJson)
        {
            await EntityRecordExport.WriteJsonAsync(level, output, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var writer = new StreamWriter(output, new UTF8Encoding(false, true), 4096, leaveOpen: true);
        if (request.Level is { } textLevel)
        {
            await EntityRecordExport.WriteTextAsync(textLevel, writer, cancellationToken).ConfigureAwait(false);
        }
        else if (request.Definition is { } definition)
        {
            foreach (var (key, value) in definition.Resolved)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteAsync(key.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync("=".AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync(value.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync("\n".AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
        else if (request.Script is { } script)
        {
            foreach (var line in script.Lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteAsync(line.Raw.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.WriteAsync("\n".AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            throw new InvalidOperationException("The entity export has no captured document.");
        }
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
