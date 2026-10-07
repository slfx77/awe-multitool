using System.Text;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Writes captured script, table and definition exports for native jobs and CLI commands without rereading the source.</summary>
internal sealed class ScriptExportOperation : IExecutableOperation<ScriptExportRequest, bool>
{
    /// <summary>Serializes a captured input off the UI thread and publishes only its completed staged output.</summary>
    /// <param name="request">The retained parsed input and output plan.</param>
    /// <param name="cancellationToken">Cancels serialization, flushing and publication.</param>
    /// <returns>True after the original writer succeeds; write and serialization failures propagate unchanged.</returns>
    public Task<bool> ExecuteAsync(ScriptExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => WriteAsync(request, cancellationToken), cancellationToken);

    /// <summary>Executes the same staged write synchronously for CLI callers without capturing their synchronization context.</summary>
    /// <param name="request">The captured parsed data or merged TSV text.</param>
    /// <param name="cancellationToken">Cancels serialization and publication while preserving an existing destination.</param>
    /// <returns>True only after the complete output write returns successfully.</returns>
    public static bool Execute(ScriptExportRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(request, cancellationToken).GetAwaiter().GetResult();

    /// <summary>Delegates generation-4 content to its existing entity writer and stages the other script representations without a document buffer.</summary>
    /// <param name="request">The borrowed parsed data and captured path plan.</param>
    /// <param name="cancellationToken">Cancellation through serialization and the final publication boundary.</param>
    /// <returns>True after publication; no cancellation check follows a successful replacement.</returns>
    private static async Task<bool> WriteAsync(ScriptExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var destination = Destination(request);
        if (request.Gen4Text is { } source)
        {
            var entityRequest = source.Definition is { } definition
                ? new EntityRecordExportRequest(definition, destination)
                : new EntityRecordExportRequest(source.Script!, destination);
            return EntityRecordExportOperation.Execute(entityRequest, cancellationToken);
        }
        await StagedStreamExport.WriteGeneratedAsync(destination,
            (output, token) => SerializeAsync(request, output, token), overwrite: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Resolves the existing format-specific path or its captured batch reservation without reading source bytes.</summary>
    /// <param name="request">The unchanged captured input and output convention.</param>
    /// <returns>The exact path used by the staged writer.</returns>
    internal static string Destination(ScriptExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PlannedDestination is { } planned) return planned;
        if (request.SourcePath is null) return request.OutputPath;
        var extension = request.Gen4Text switch
        {
            { Definition: not null } => ".def.txt",
            { Script: not null } => ".script.txt",
            _ => request.Level is not null || request.AsJson ? ".json" : ".txt"
        };
        return GuiDestination(request.Root, request.SourcePath, request.OutputPath, extension);
    }

    /// <summary>Writes one captured representation to a borrowed stream, retaining its original encoding and field order.</summary>
    /// <param name="request">The parsed level/table or already assembled merged TSV text.</param>
    /// <param name="output">The staged stream owned by Shared; serializers leave it open.</param>
    /// <param name="cancellationToken">Cancels between rows and during output writes.</param>
    /// <returns>Completion after every encoded byte has been flushed into the staging stream.</returns>
    private static async Task SerializeAsync(ScriptExportRequest request, Stream output, CancellationToken cancellationToken)
    {
        if (request.Level is { } level)
        {
            await GamJsonWriter.WriteToAsync(level, output, cancellationToken).ConfigureAwait(false);
        }
        else if (request.Table is { } jsonTable && request.AsJson)
        {
            await ScriptTableExport.WriteJsonAsync(jsonTable, output, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using var writer = new StreamWriter(output, new UTF8Encoding(false, true), 4096, leaveOpen: true);
            if (request.Table is { } table)
            {
                var first = true;
                foreach (var line in table.Lines)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!first) await writer.WriteAsync("\n".AsMemory(), cancellationToken).ConfigureAwait(false);
                    await writer.WriteAsync(line.Text.AsMemory(), cancellationToken).ConfigureAwait(false);
                    first = false;
                }
            }
            else
            {
                var text = request.Text ?? throw new InvalidOperationException("The script export has no captured payload.");
                await writer.WriteAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Preserves relative GUI output paths and the filename fallback for sources outside the captured root.</summary>
    /// <param name="root">The original scan root, independent of the current browser source.</param>
    /// <param name="sourcePath">The captured level, table, definition or script path.</param>
    /// <param name="folder">The chosen export directory.</param>
    /// <param name="extension">The representation's .json, .txt, .def.txt or .script.txt output suffix.</param>
    /// <returns>A destination inside the chosen output tree using the existing containment rule.</returns>
    public static string GuiDestination(string? root, string sourcePath, string folder, string extension)
    {
        var relative = root is null ? Path.GetFileName(sourcePath) : Path.GetRelativePath(root, sourcePath);
        if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
            relative = Path.GetFileName(sourcePath);
        return Path.Combine(folder, Path.ChangeExtension(relative, extension));
    }
}
