using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Captures a prepared model and its CLI interchange or GUI presentation-material export policy.</summary>
/// <remarks>The caller retains stable input until execution finishes. Preparation owns its source-independent
/// geometry and textures; this request never reads a later UI selection or acquires an unrelated source.</remarks>
internal sealed class ModelExportRequest
{
    /// <summary>Captures a CLI model for disk export, including additive-alpha baking and explicit matrix sidecars when required.</summary>
    /// <param name="document">The completed application model, borrowed without mutation.</param>
    /// <param name="outputDirectory">The captured destination directory; empty geometry creates no output directory.</param>
    /// <param name="stem">The caller's existing output stem, validated by the shared exporter at publication.</param>
    public ModelExportRequest(LegacyModelDocument document, string outputDirectory, string stem)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        OutputDirectory = outputDirectory;
        Stem = stem;
        Intent = GltfModelExporter.GetInterchangeIntent(document);
    }

    /// <summary>Captures a GUI preparation with complete generated skin bindings or exact original GLB bytes.</summary>
    /// <param name="prepared">The completed preparation, retained through deferred encoding and publication.</param>
    /// <param name="outputDirectory">The captured destination directory.</param>
    /// <param name="stem">The caller's existing output stem.</param>
    public ModelExportRequest(ModelPreviewPreparation prepared, string outputDirectory, string stem)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        Prepared = prepared;
        OutputDirectory = outputDirectory;
        Stem = stem;
        Intent = GltfExportIntent.Viewer;
    }

    /// <summary>Captures a GUI batch source for worker-owned preparation using private texture and companion resolvers.</summary>
    /// <param name="source">The exact model occurrence and existing parsing and animation choices.</param>
    /// <param name="root">The captured install root, or null for the existing independently opened source policy.</param>
    /// <param name="outputDirectory">The captured destination directory.</param>
    /// <param name="stem">The caller's existing output stem.</param>
    /// <param name="sourceContext">Optional private resolver state shared only by this job's serialized items.</param>
    public ModelExportRequest(ModelPreviewRequest source, string? root, string outputDirectory, string stem,
        ModelExportSourceContext? sourceContext = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        Source = source;
        Root = root;
        if (sourceContext is not null && !string.Equals(sourceContext.Root, root, StringComparison.Ordinal))
            throw new ArgumentException("The export context must retain the captured source root.", nameof(sourceContext));
        SourceContext = sourceContext ?? new ModelExportSourceContext(root);
        OutputDirectory = outputDirectory;
        Stem = stem;
        Intent = GltfExportIntent.Viewer;
    }

    /// <summary>Gets the interchange model, or null for a prepared GUI export.</summary>
    public LegacyModelDocument? Document { get; }
    /// <summary>Gets the retained GUI preparation, or null for an interchange model.</summary>
    public ModelPreviewPreparation? Prepared { get; }
    /// <summary>Gets the deferred batch input, or null when the request already has a prepared model.</summary>
    public ModelPreviewRequest? Source { get; }
    /// <summary>Gets the captured install root for deferred source preparation.</summary>
    public string? Root { get; }
    /// <summary>Gets the private serialized job's preparation caches, or null for already prepared input.</summary>
    internal ModelExportSourceContext? SourceContext { get; }
    /// <summary>Gets the explicit encoding policy selected by the input constructor.</summary>
    public GltfExportIntent Intent { get; }
    /// <summary>Gets the captured output directory.</summary>
    public string OutputDirectory { get; }
    /// <summary>Gets the captured output filename stem.</summary>
    public string Stem { get; }

    /// <summary>Gets whether atomic publication may replace an existing file; established callers retain replacement by default.</summary>
    public bool Overwrite { get; init; } = true;
}
