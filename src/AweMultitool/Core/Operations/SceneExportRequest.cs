using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Core.Operations;

/// <summary>A captured scene export with explicit selected/batch policy and optional matching preview pixels.</summary>
internal sealed class SceneExportRequest
{
    /// <summary>Freezes the layer choices and admits preview reuse only for the exact source occurrence and choices.</summary>
    /// <param name="entry">The captured scene occurrence, not a later UI selection.</param>
    /// <param name="root">The captured install root used to resolve companion art.</param>
    /// <param name="destination">The exact CLI PNG path, or chosen GUI output root when relative layout is requested.</param>
    /// <param name="options">The layer and depth choices to freeze.</param>
    /// <param name="prepared">Optional borrowed preview, retained until this request completes.</param>
    /// <param name="requireDrawableArt">Batch/CLI exports omit scenes with no resolved art; selected exports retain transparent output.</param>
    /// <param name="skipExpectedFailures">GUI batch exports retain their false result for data, I/O and access failures.</param>
    /// <param name="useRelativeLayout">Resolve the GUI relative path during execution, inside the per-item failure boundary.</param>
    public SceneExportRequest(SceneEntry entry, string root, string destination, SceneCompositorOptions options,
        SceneRender? prepared = null, bool requireDrawableArt = false, bool skipExpectedFailures = false, bool useRelativeLayout = false)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(options);
        Entry = entry;
        Root = root;
        Destination = destination;
        Options = SceneComposition.Snapshot(options);
        Prepared = prepared is not null && ReferenceEquals(prepared.Entry, entry) &&
            string.Equals(prepared.Root, root, StringComparison.Ordinal) &&
            SceneComposition.SameOptions(prepared.Options, Options) ? prepared : null;
        RequireDrawableArt = requireDrawableArt;
        SkipExpectedFailures = skipExpectedFailures;
        UseRelativeLayout = useRelativeLayout;
    }

    public SceneEntry Entry { get; }
    public string Root { get; }
    public string Destination { get; }
    public SceneCompositorOptions Options { get; }
    public SceneRender? Prepared { get; }
    public bool RequireDrawableArt { get; }
    public bool SkipExpectedFailures { get; }
    public bool UseRelativeLayout { get; }
}
