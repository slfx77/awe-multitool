using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Operations;

/// <summary>Retains private texture and companion caches for one sequential model export job.</summary>
/// <remarks>The caller holds the source lease and shares this context only among that job's ordered items.
/// Preview resolvers and other jobs never use these mutable caches. No file handle is retained by the context.</remarks>
internal sealed class ModelExportSourceContext
{
    private readonly Dictionary<string, GameTextureLibrary> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AseCompanionIndex> _companions = new(StringComparer.Ordinal);
    private GrannyTextureLibrary? _grannyTextures;

    /// <summary>Captures the install root without scanning or decoding until an item executes.</summary>
    /// <param name="root">The retained source root, or null for independently opened models.</param>
    internal ModelExportSourceContext(string? root) => Root = root;

    /// <summary>Gets the captured install root shared by this job's source recipes.</summary>
    internal string? Root { get; }

    /// <summary>Prepares one source using private caches reused by later items in the same serialized job.</summary>
    /// <param name="source">The captured occurrence and original format options.</param>
    /// <param name="cancellationToken">The independent export token checked before resolver work and by preparation.</param>
    /// <returns>Owned prepared content whose lifetime no longer depends on the resolver caches.</returns>
    internal ModelPreviewPreparation Prepare(ModelPreviewRequest source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GameTextureLibrary? textures = null;
        AseCompanionIndex? companions = null;
        GrannyTextureLibrary? grannyTextures = null;
        if (source.Source == ModelSource.Ase)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(source.Path))!;
            var textureRoot = Root ?? directory;
            if (!_textures.TryGetValue(textureRoot, out textures))
            {
                textures = Root is null
                    ? GameTextureLibrary.ForFile(source.Path, cancellationToken: cancellationToken)
                    : new GameTextureLibrary(Root, cancellationToken: cancellationToken);
                _textures.Add(textureRoot, textures);
            }
            if (!_companions.TryGetValue(directory, out companions))
            {
                companions = new AseCompanionIndex(directory);
                _companions.Add(directory, companions);
            }
        }
        else if (Root is not null && source.Source is ModelSource.Granny1 or ModelSource.Granny2)
            grannyTextures = _grannyTextures ??= new GrannyTextureLibrary(Root);
        return ModelPreviewBuilder.Prepare(source, textures, grannyTextures, companions, cancellationToken);
    }
}
