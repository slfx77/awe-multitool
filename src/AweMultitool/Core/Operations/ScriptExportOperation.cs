using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Writes captured script/table exports for native jobs and CLI commands without rereading the source.</summary>
internal sealed class ScriptExportOperation : IExecutableOperation<ScriptExportRequest, bool>
{
    /// <summary>Runs a captured write off the UI thread; an admitted write completes before cancellation retires its job.</summary>
    /// <param name="request">The retained parsed input and output plan.</param>
    /// <param name="cancellationToken">Cancellation before worker admission.</param>
    /// <returns>True after the original writer succeeds; write and serialization failures propagate unchanged.</returns>
    public Task<bool> ExecuteAsync(ScriptExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => Execute(request), cancellationToken);

    /// <summary>Executes the same write synchronously for CLI callers, preserving their existing cancellation boundaries.</summary>
    /// <param name="request">The captured parsed data or merged TSV text.</param>
    /// <returns>True only after the complete output write returns successfully.</returns>
    public static bool Execute(ScriptExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var extension = request.Level is not null || request.AsJson ? ".json" : ".txt";
        var destination = request.SourcePath is null ? request.OutputPath :
            GuiDestination(request.Root, request.SourcePath, request.OutputPath, extension);
        if (request.Level is { } level)
        {
            GamJsonWriter.WriteTo(level, destination);
        }
        else if (request.Table is { } jsonTable && request.AsJson)
        {
            ScriptTableExport.WriteJson(jsonTable, destination);
        }
        else
        {
            // Keep directory creation before serialization, as in the original table writers.
            var directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var text = request.Table is { } table
                ? table.ToText()
                : request.Text ?? throw new InvalidOperationException("The script export has no captured payload.");
            File.WriteAllText(destination, text);
        }
        return true;
    }

    /// <summary>Preserves relative GUI output paths and the filename fallback for sources outside the captured root.</summary>
    /// <param name="root">The original scan root, independent of the current browser source.</param>
    /// <param name="sourcePath">The captured level or table path.</param>
    /// <param name="folder">The chosen export directory.</param>
    /// <param name="extension">The existing .json or .txt output suffix.</param>
    /// <returns>A destination inside the chosen output tree using the existing containment rule.</returns>
    public static string GuiDestination(string? root, string sourcePath, string folder, string extension)
    {
        var relative = root is null ? Path.GetFileName(sourcePath) : Path.GetRelativePath(root, sourcePath);
        if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
            relative = Path.GetFileName(sourcePath);
        return Path.Combine(folder, Path.ChangeExtension(relative, extension));
    }
}
