using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Core.Operations;

/// <summary>Captures one Granny conversion input and its explicitly selected animation and texture consumers.</summary>
/// <remarks>The caller retains the resolver and optional parsed animation until execution finishes, serializes
/// requests sharing mutable resolver state, and handles per-model failures independently.</remarks>
internal sealed class GrannyModelPreparationRequest
{
    /// <summary>Captures source paths and borrowed resolver state without opening source files.</summary>
    /// <param name="modelPath">The exact model to read.</param>
    /// <param name="textureLibrary">The serialized job's installed-art resolver.</param>
    /// <param name="animateOwnAnimation">Includes a Granny 1 self-contained clip when present.</param>
    /// <param name="animationPath">An explicitly selected animation source, or null.</param>
    /// <param name="granny2Animation">Optional prevalidated Granny 2 tree with the corresponding animation path.</param>
    /// <param name="observeTextures">Synchronous callback receiving original texture order before GR2 model construction
    /// or after successful GR1 construction. Exceptions stop this input and leave prior outputs intact.</param>
    public GrannyModelPreparationRequest(string modelPath, GrannyTextureLibrary textureLibrary,
        bool animateOwnAnimation = false, string? animationPath = null, Gr2TypeTree? granny2Animation = null,
        Action<IReadOnlyList<GrannyTextureExportItem>>? observeTextures = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(textureLibrary);
        ModelPath = modelPath;
        TextureLibrary = textureLibrary;
        AnimateOwnAnimation = animateOwnAnimation;
        AnimationPath = animationPath;
        Granny2Animation = granny2Animation;
        ObserveTextures = observeTextures;
    }

    /// <summary>Gets the exact source path.</summary>
    public string ModelPath { get; }
    /// <summary>Gets the borrowed resolver; its caller serializes access.</summary>
    public GrannyTextureLibrary TextureLibrary { get; }
    /// <summary>Gets whether conversion includes the source's own Granny 1 clip when available.</summary>
    public bool AnimateOwnAnimation { get; }
    /// <summary>Gets the explicit animation path without sibling discovery.</summary>
    public string? AnimationPath { get; }
    /// <summary>Gets the optional validated tree, retained without mutation.</summary>
    public Gr2TypeTree? Granny2Animation { get; }
    /// <summary>Gets the optional synchronous consumer of prepared texture items.</summary>
    public Action<IReadOnlyList<GrannyTextureExportItem>>? ObserveTextures { get; }
}
