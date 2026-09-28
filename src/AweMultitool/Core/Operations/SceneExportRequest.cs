using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Operations;

/// <summary>A captured scene export with explicit selected/batch policy and optional matching preview pixels.</summary>
internal sealed class SceneExportRequest
{
    /// <summary>Freezes the layer choices and admits preview reuse only for the exact source occurrence and choices.</summary>
    /// <param name="entry">The captured scene occurrence, not a later UI selection.</param>
    /// <param name="root">The captured install root used to resolve companion art.</param>
    /// <param name="destination">The exact output path, or chosen GUI output root when relative layout is requested.
    /// Grids use the resolved PNG path's directory and stem to name their separate output files.</param>
    /// <param name="options">The layer and depth choices to freeze.</param>
    /// <param name="prepared">Optional borrowed preview, retained until this request completes.</param>
    /// <param name="requireDrawableArt">PNG batch/CLI exports omit scenes with no resolved art; metadata always retains the scene.</param>
    /// <param name="skipExpectedFailures">PNG GUI batches retain their false result for expected failures; metadata failures propagate per item.</param>
    /// <param name="useRelativeLayout">Resolve the GUI relative path during execution, inside the per-item failure boundary.</param>
    /// <param name="format">The captured representation; existing callers continue to request PNG.</param>
    public SceneExportRequest(SceneEntry entry, string root, string destination, SceneCompositorOptions options,
        SceneRender? prepared = null, bool requireDrawableArt = false, bool skipExpectedFailures = false, bool useRelativeLayout = false,
        SceneExportFormat format = SceneExportFormat.Png)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(format)) throw new ArgumentOutOfRangeException(nameof(format));
        Entry = entry;
        Root = root;
        Destination = destination;
        Options = SceneComposition.Snapshot(options);
        Prepared = format == SceneExportFormat.Png && prepared is not null && ReferenceEquals(prepared.Entry, entry) &&
            string.Equals(prepared.Root, root, StringComparison.Ordinal) &&
            SceneComposition.SameOptions(prepared.Options, Options) ? prepared : null;
        RequireDrawableArt = requireDrawableArt;
        SkipExpectedFailures = skipExpectedFailures;
        UseRelativeLayout = useRelativeLayout;
        Format = format;
    }

    public SceneEntry Entry { get; }
    public string Root { get; }
    public string Destination { get; }
    public SceneCompositorOptions Options { get; }
    public SceneRender? Prepared { get; }
    public bool RequireDrawableArt { get; }
    public bool SkipExpectedFailures { get; }
    public bool UseRelativeLayout { get; }
    /// <summary>The immutable output representation, independent of later format-picker changes.</summary>
    public SceneExportFormat Format { get; }
}
