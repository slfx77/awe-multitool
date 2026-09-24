using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     Loads one Granny model into the shared renderer-neutral document, with animation only when the
///     caller asks for the model's own Granny 1 clip or supplies one exact same-generation animation file.
/// </summary>
public static class GrannyModelLoader
{
    private const int GrnBone = 0x0506;
    private const int GrnGeometry = 0x0601;
    private const int GrnBinding = 0x0c03;
    private const int GrnSurface = 0x0e06;
    private const int GrnTrack = 0x1204;

    /// <summary>
    ///     Loads a model and resolves external art from the installed payload containing it.
    /// </summary>
    /// <param name="animateOwnAnimation">
    ///     Plays a Granny 1 file's own self-contained clip. This is invalid for Granny 2, whose
    ///     animation selection is always an explicit file path.
    /// </param>
    /// <param name="animationPath">
    ///     An explicitly selected animation file of the model's Granny generation. No sibling is discovered or guessed.
    /// </param>
    /// <param name="modelPath">The exact model to parse.</param>
    /// <param name="content">Optional fingerprint of the exact model, animation and companion reads.</param>
    /// <param name="cancellationToken">Cancellation supplied to Granny 2 model and authored texture preparation.</param>
    public static LegacyModelDocument? Load(
        string modelPath,
        bool animateOwnAnimation = false,
        string? animationPath = null, SourceReadFingerprint? content = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        var textureLibrary = new GrannyTextureLibrary(FindInstallRoot(modelPath), content);
        return Load(modelPath, textureLibrary, animateOwnAnimation, animationPath, content, cancellationToken);
    }

    /// <summary>
    ///     Loads a model while reusing an installed game's texture index across multiple selections.
    /// </summary>
    /// <param name="modelPath">The exact model to parse.</param>
    /// <param name="textureLibrary">The existing source-art resolver; tracked callers supply a fresh resolver using the same fingerprint.</param>
    /// <param name="animateOwnAnimation">Whether Granny 1 uses its self-contained animation.</param>
    /// <param name="animationPath">Explicit same-generation Granny animation path, or null for the base pose.</param>
    /// <param name="content">Optional exact-read fingerprint shared with the texture resolver.</param>
    /// <param name="cancellationToken">Cancellation supplied to Granny 2 model and authored texture preparation.</param>
    public static LegacyModelDocument? Load(
        string modelPath,
        GrannyTextureLibrary textureLibrary,
        bool animateOwnAnimation = false,
        string? animationPath = null, SourceReadFingerprint? content = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(textureLibrary);
        ValidateAnimationSelection(animateOwnAnimation, animationPath);

        var modelData = SourceFileRead.ReadAllBytes(modelPath, content);
        var modelName = Path.GetFileNameWithoutExtension(modelPath);
        if (Gr2Container.IsGranny2(modelData))
        {
            if (animateOwnAnimation)
            {
                throw new ArgumentException(
                    "A Granny 2 animation must be selected explicitly with animationPath.",
                    nameof(animateOwnAnimation));
            }

            var modelTree = ParseGranny2(modelData, modelPath);
            var document = animationPath is null
                ? Gr2ModelBuilder.Build(
                    modelTree,
                    modelName,
                    textureName => textureLibrary.Resolve(
                        modelPath, textureName, false), sourceIdentity: Path.GetFullPath(modelPath), cancellationToken: cancellationToken)
                : BuildAnimatedGranny2(
                    modelTree, modelPath, modelName, animationPath, textureLibrary, content, cancellationToken);

            if (animationPath is not null &&
                (document is null || !HasAnimationChannels(document)))
            {
                throw new InvalidDataException(
                    $"Animation '{Path.GetFileName(animationPath)}' has no channels matching " +
                    $"model '{Path.GetFileName(modelPath)}'.");
            }

            return document;
        }

        if (!GrannyFile.IsGranny(modelData))
        {
            throw new InvalidDataException(
                $"{Path.GetFileName(modelPath)} is not a Granny 1 or Granny 2 file.");
        }

        var modelFile = GrannyFile.Parse(modelData, Path.GetFileName(modelPath));
        var granny1Document = animationPath is null
            ? GrnModelBuilder.Build(modelFile, modelName,
                textureName => textureLibrary.Resolve(modelPath, textureName),
                animateOwnAnimation, sourceIdentity: Path.GetFullPath(modelPath))
            : GrnModelBuilder.Build(modelFile, ReadGranny1Animation(animationPath, content), modelName,
                textureName => textureLibrary.Resolve(modelPath, textureName),
                sourceIdentity: Path.GetFullPath(modelPath), animationSourceIdentity: Path.GetFullPath(animationPath));
        if ((animateOwnAnimation || animationPath is not null) &&
            (granny1Document is null || !HasAnimationChannels(granny1Document)))
        {
            throw new InvalidDataException(
                animationPath is null
                    ? $"{Path.GetFileName(modelPath)} does not contain a usable self-contained animation."
                    : $"Animation '{Path.GetFileName(animationPath)}' has no usable channels matching model '{Path.GetFileName(modelPath)}'.");
        }

        return granny1Document;
    }

    /// <summary>Reads the explicitly selected Granny 1 animation through the existing source fingerprint owner.</summary>
    /// <param name="path">The selected source; no nearby file is substituted.</param>
    /// <param name="content">Optional shared fingerprint and cancellation for exact companion reads.</param>
    /// <returns>The parsed same-generation source; clip validation belongs to the model builder.</returns>
    /// <exception cref="InvalidDataException">The selected bytes are not a Granny 1 container.</exception>
    private static GrannyFile ReadGranny1Animation(string path, SourceReadFingerprint? content)
    {
        var data = SourceFileRead.ReadAllBytes(path, content);
        if (!GrannyFile.IsGranny(data))
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a Granny 1 file.");
        return GrannyFile.Parse(data, Path.GetFileName(path));
    }

    /// <summary>
    ///     Reads only enough structure to decide whether a source browser should offer the file as a
    ///     model. It does not decode geometry, textures, or animation curves.
    /// </summary>
    public static GrannyModelInfo Inspect(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var data = File.ReadAllBytes(path);
        if (Gr2Container.IsGranny2(data))
        {
            var tree = ParseGranny2(data, path);
            return new GrannyModelInfo(
                true,
                HasRenderableGranny2Binding(tree),
                false);
        }

        if (!GrannyFile.IsGranny(data))
        {
            throw new InvalidDataException(
                $"{Path.GetFileName(path)} is not a Granny 1 or Granny 2 file.");
        }

        var file = GrannyFile.Parse(data, Path.GetFileName(path));
        var records = file.Body?.Records ?? [];
        var bones = records.Count(static record => record.Code == GrnBone);
        var tracks = records.Count(static record => record.Code == GrnTrack);
        var hasModel = bones > 0 &&
                       records.Any(static record => record.Code == GrnGeometry) &&
                       records.Any(static record => record.Code == GrnBinding) &&
                       records.Any(static record => record.Code == GrnSurface);
        return new GrannyModelInfo(
            false,
            hasModel,
            hasModel && tracks == bones);
    }

    /// <summary>Applies one explicitly selected Granny 2 source to its model using existing skeleton matching.</summary>
    /// <param name="modelTree">The parsed model whose geometry and skeleton remain authoritative.</param>
    /// <param name="modelPath">Physical model source identity.</param>
    /// <param name="modelName">Existing display label.</param>
    /// <param name="animationPath">Exact selected clip source.</param>
    /// <param name="textureLibrary">Borrowed source-art resolver.</param>
    /// <param name="content">Optional same-read fingerprint.</param>
    /// <param name="cancellationToken">Cancellation supplied to Granny 2 model and authored texture preparation.</param>
    /// <returns>The existing composed model, or null when no renderable model is available.</returns>
    private static LegacyModelDocument? BuildAnimatedGranny2(
        Gr2TypeTree modelTree,
        string modelPath,
        string modelName,
        string animationPath,
        GrannyTextureLibrary textureLibrary, SourceReadFingerprint? content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(animationPath))
        {
            throw new FileNotFoundException(
                "The selected Granny 2 animation file was not found.", animationPath);
        }

        var animationData = SourceFileRead.ReadAllBytes(animationPath, content);
        if (!Gr2Container.IsGranny2(animationData))
        {
            throw new InvalidDataException(
                $"{Path.GetFileName(animationPath)} is not a Granny 2 file.");
        }

        var animationTree = ParseGranny2(animationData, animationPath);
        if (Gr2AnimationReader.Read(animationTree).Count == 0)
        {
            throw new InvalidDataException(
                $"{Path.GetFileName(animationPath)} does not contain any Granny 2 animation clips.");
        }

        return Gr2ModelBuilder.Build(
            modelTree,
            animationTree,
            modelName,
            textureName => textureLibrary.Resolve(
                modelPath, textureName, false), sourceIdentity: Path.GetFullPath(modelPath),
            animationSourceIdentity: Path.GetFullPath(animationPath), cancellationToken: cancellationToken);
    }

    private static Gr2TypeTree ParseGranny2(byte[] data, string path)
    {
        return Gr2TypeTree.Parse(Gr2Container.Parse(data, Path.GetFileName(path)));
    }

    private static void ValidateAnimationSelection(
        bool animateOwnAnimation,
        string? animationPath)
    {
        if (animationPath is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(animationPath);
        }

        if (animateOwnAnimation && animationPath is not null)
        {
            throw new ArgumentException(
                "A model cannot use its own Granny 1 animation and a separate animation file together.");
        }
    }

    private static bool HasAnimationChannels(LegacyModelDocument document)
    {
        return document.SkeletalAnimations.Any(clip =>
            clip.Tracks.Any(track =>
                track.Translations is { Count: > 0 } ||
                track.Rotations is { Count: > 0 } ||
                track.Scales is { Count: > 0 }) ||
            clip.MatrixTracks.Any(track =>
                track.Times.Count > 0 && track.Matrices.Count > 0));
    }

    private static bool HasRenderableGranny2Binding(Gr2TypeTree tree)
    {
        var models = FindMember(tree.RootObject, "Models")?.ReadObjects();
        if (models is null)
        {
            return false;
        }

        foreach (var model in models)
        {
            var bindings = model is null
                ? null
                : FindMember(model, "MeshBindings")?.ReadObjects();
            if (bindings is null)
            {
                continue;
            }

            foreach (var binding in bindings)
            {
                var mesh = binding is null ? null : FindMember(binding, "Mesh")?.ReadObject();
                if (mesh is not null && HasRenderableGranny2Mesh(mesh))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasRenderableGranny2Mesh(Gr2Object mesh)
    {
        var materials = FindMember(mesh, "MaterialBindings")?.ReadObjects();
        var vertexData = FindMember(mesh, "PrimaryVertexData")?.ReadObject();
        var topology = FindMember(mesh, "PrimaryTopology")?.ReadObject();
        return materials is { Count: > 0 } &&
               vertexData is not null &&
               FindMember(vertexData, "Vertices")?.ReadObjects().Count > 0 &&
               topology is not null &&
               FindMember(topology, "Groups")?.ReadObjects().Count > 0;
    }

    private static Gr2ObjectMember? FindMember(Gr2Object value, string name)
    {
        return value.Members.FirstOrDefault(member =>
            string.Equals(member.Definition.Name, name, StringComparison.Ordinal));
    }

    private static string FindInstallRoot(string modelPath)
    {
        var directory = new FileInfo(Path.GetFullPath(modelPath)).Directory;
        var fallback = directory?.FullName ?? ".";
        for (var current = directory; current is not null; current = current.Parent)
        {
            if (current.Name.Equals("DATA1", StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(Path.Combine(current.FullName, "png")) ||
                Directory.Exists(Path.Combine(current.FullName, "omt")))
            {
                return current.FullName;
            }
        }

        return fallback;
    }
}
