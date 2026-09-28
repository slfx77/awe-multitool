// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Operations;

/// <summary>Captures a scene and the destination family for its authored walk grids and tile maps.</summary>
internal sealed class SceneGridExportRequest
{
    /// <summary>Borrows an already parsed scene and its original source through the complete export.</summary>
    /// <param name="scene">The caller-owned document, including every borrowed record range.</param>
    /// <param name="outputDirectory">The planned directory containing this scene's PNG files.</param>
    /// <param name="fileStem">The source filename without its extension, before grid suffixes.</param>
    public SceneGridExportRequest(SceneDocument scene, string outputDirectory, string fileStem)
        : this(outputDirectory, fileStem)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Scene = scene;
    }

    /// <summary>Validates destination values shared by borrowed and independently opened inputs.</summary>
    /// <param name="outputDirectory">The planned destination directory.</param>
    /// <param name="fileStem">The original filename stem.</param>
    private SceneGridExportRequest(string outputDirectory, string fileStem)
    {
        ArgumentNullException.ThrowIfNull(outputDirectory);
        ArgumentNullException.ThrowIfNull(fileStem);
        OutputDirectory = outputDirectory;
        FileStem = fileStem;
    }

    /// <summary>Captures a source-bound opener without requiring a physical input path.</summary>
    /// <param name="openScene">Opens an independently owned document; ownership transfers only after the factory returns successfully.</param>
    /// <param name="outputDirectory">The planned destination directory.</param>
    /// <param name="fileStem">The original filename stem.</param>
    /// <returns>A request whose operation disposes the opened document on success, failure, or cancellation.</returns>
    /// <remarks>The caller retains any enclosing asset lease until execution completes. The factory must clean up inputs when opening fails.</remarks>
    public static SceneGridExportRequest FromSource(Func<CancellationToken, ValueTask<SceneDocument>> openScene,
        string outputDirectory, string fileStem)
    {
        ArgumentNullException.ThrowIfNull(openScene);
        return new SceneGridExportRequest(outputDirectory, fileStem) { OpenScene = openScene };
    }

    /// <summary>Gets the borrowed document, or null when the request opens an independent source.</summary>
    public SceneDocument? Scene { get; }

    /// <summary>Gets the opener whose successful result transfers ownership to the operation.</summary>
    internal Func<CancellationToken, ValueTask<SceneDocument>>? OpenScene { get; private init; }

    /// <summary>Gets the captured destination directory.</summary>
    public string OutputDirectory { get; }

    /// <summary>Gets the captured source filename stem.</summary>
    public string FileStem { get; }

    /// <summary>Gets the optional synchronous observer invoked before each admitted output is planned or written.</summary>
    /// <remarks>This preserves CLI attempt counters, including a failed publication. It runs on the operation worker,
    /// must not update native controls, and may throw to stop the operation. Completed output is recorded only in the result.</remarks>
    public Action<SceneGridExportKind>? Attempting { get; init; }
}
