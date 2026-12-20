using System.Security.Cryptography;
using Slfx77.Multitool.Core.Models;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     Loads one Granny model with an explicit animation selection. Native preparation supports own clips
///     from either generation; legacy loading retains its Granny 1 own-clip or same-generation external-file policy.
/// </summary>
public static class GrannyModelLoader
{
    /// <summary>Maximum encoded bytes retained for each model or explicit animation input, separate from decoded allocations.</summary>
    public const int MaximumSourceBytes = GrannySource.MaximumSourceBytes;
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
        var textureLibrary = new GrannyTextureLibrary(FindInstallRoot(modelPath, cancellationToken), content);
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
        ArgumentNullException.ThrowIfNull(textureLibrary);
        return LoadCore(modelPath, animateOwnAnimation, animationPath, content,
            (model, animation, _) => BuildGranny1(model, animation, modelPath, textureLibrary,
                animateOwnAnimation, animationPath, cancellationToken),
            (model, animation, _) => BuildGranny2(model, animation, modelPath, textureLibrary,
                animationPath, cancellationToken, content: content), HasAnimationChannels, cancellationToken: cancellationToken);
    }

    /// <summary>Prepares both Granny generations directly for Shared through their existing source interpretation.</summary>
    /// <param name="modelPath">The exact model source; format detection still follows its bytes.</param>
    /// <param name="textureLibrary">Borrowed source art resolver, or null to create the existing install-root resolver.</param>
    /// <param name="animateOwnAnimation">Whether this native preparation selects the model's self-contained clip or clips.</param>
    /// <param name="animationPath">An explicitly selected same-generation animation source.</param>
    /// <param name="content">Optional fingerprint shared by model, animation and companion reads.</param>
    /// <param name="cancellationToken">Cancels reading boundaries and owned appearance construction.</param>
    /// <returns>Owned preparation, or null when the source contains no model.</returns>
    /// <exception cref="InvalidDataException">The source or explicit animation is malformed or incompatible.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled before publication.</exception>
    internal static ModelPreviewPreparation? LoadPrepared(string modelPath,
        GrannyTextureLibrary? textureLibrary = null, bool animateOwnAnimation = false,
        string? animationPath = null, SourceReadFingerprint? content = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        cancellationToken.ThrowIfCancellationRequested();
        textureLibrary ??= new GrannyTextureLibrary(FindInstallRoot(modelPath, cancellationToken), content);
        textureLibrary.ResetMaterialContext();
        return LoadCore(modelPath, animateOwnAnimation, animationPath, content,
            (model, animation, provenance) => AweMultitool.Core.Formats.Mesh.Sources.GrnModelAppearanceBuilder.Prepare(model, animation,
                Path.GetFileNameWithoutExtension(modelPath),
                textureName => textureLibrary.Resolve(modelPath, textureName, cancellationToken), animateOwnAnimation,
                Path.GetFullPath(modelPath), animationPath is null ? null : Path.GetFullPath(animationPath),
                cancellationToken, materialName => textureLibrary.ResolveMaterial(modelPath, materialName, cancellationToken), provenance),
            (model, animation, provenance) => AweMultitool.Core.Formats.Mesh.Sources.Gr2ModelAppearanceBuilder.Prepare(model, animation,
                Path.GetFileNameWithoutExtension(modelPath),
                textureName => textureLibrary.Resolve(modelPath, textureName, false, cancellationToken),
                Path.GetFullPath(modelPath), animationPath is null ? null : Path.GetFullPath(animationPath),
                Gr2MaterialTextureProfile.Find(modelPath, content, cancellationToken), provenance, cancellationToken),
            HasPreparedAnimationChannels,
            prepareGranny2Own: (model, clips, provenance) => PrepareOwnGranny2(model, clips, modelPath,
                textureLibrary, content, provenance, cancellationToken), retainSourceProvenance: true,
            cancellationToken: cancellationToken);
    }

    /// <summary>Prepares legacy conversion through the same readers and builders as interactive loading.</summary>
    /// <param name="modelPath">The exact model input, read in cancellable chunks under its existing conversion byte limit.</param>
    /// <param name="textures">The caller's reusable installed-art resolver.</param>
    /// <param name="animateOwnAnimation">Includes a Granny 1 clip when present; conversion permits a static result.</param>
    /// <param name="animationPath">The explicit same-generation animation path, or null.</param>
    /// <param name="granny2Animation">An already validated Granny 2 animation, retained across preparation.</param>
    /// <param name="observeTextures">Optional synchronous texture consumer. Granny 2 textures precede model construction;
    /// Granny 1 textures follow successful model and animation validation. Observer failures propagate unchanged.</param>
    /// <param name="cancellationToken">Cancels bounded reads, texture work, and model preparation.</param>
    /// <returns>The prepared model, or null for an animation-only source.</returns>
    /// <remarks>Conversion preserves the established source-identity policy: implicit/self-contained input uses
    /// builder identities, while an explicitly selected Granny 1 animation retains exact loader source paths.
    /// Direct conversion retains its representable-array byte ceiling; explicit Granny 1 loading retains the
    /// existing 512 MiB loader ceiling. Neither policy limits decoded geometry or texture allocations.</remarks>
    internal static LegacyModelDocument? LoadForConversion(string modelPath, GrannyTextureLibrary textures,
        bool animateOwnAnimation, string? animationPath, Gr2TypeTree? granny2Animation,
        Action<IReadOnlyList<GrannyTextureExportItem>>? observeTextures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(textures);
        if (granny2Animation is not null && animationPath is null)
            throw new ArgumentException("A prepared animation requires its original source path.", nameof(animationPath));
        var granny2 = false;
        var document = LoadCore(modelPath, animateOwnAnimation, animationPath, null,
            (model, animation, _) => BuildGranny1(model, animation, modelPath, textures,
                animateOwnAnimation, animationPath, cancellationToken, includeSourceIdentity: animationPath is not null),
            (model, animation, _) =>
            {
                granny2 = true;
                if (observeTextures is not null)
                    observeTextures(GrannyTextureExporter.FromGranny2(model, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                return BuildGranny2(model, animation, modelPath, textures, animationPath, cancellationToken,
                    includeSourceIdentity: animationPath is not null && granny2Animation is null);
            }, HasAnimationChannels,
            conversion: animationPath is null || granny2Animation is not null,
            preparedGranny2Animation: granny2Animation, cancellationToken: cancellationToken);
        if (!granny2 && document is not null && observeTextures is not null)
            observeTextures(GrannyTextureExporter.FromDocument(document));
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }

    /// <summary>Reads selected sources once and applies the existing generation and animation-selection rules.</summary>
    /// <typeparam name="T">The caller's owned model or preview preparation.</typeparam>
    /// <param name="modelPath">The exact model source.</param>
    /// <param name="animateOwnAnimation">Whether the source's own clip is requested; Granny 2 requires a native preparation callback.</param>
    /// <param name="animationPath">Explicit companion animation source, without sibling substitution.</param>
    /// <param name="content">Optional same-read fingerprint.</param>
    /// <param name="prepareGranny1">Composes the parsed Granny 1 sources without reopening them.</param>
    /// <param name="prepareGranny2">Composes the parsed Granny 2 sources without reopening them.</param>
    /// <param name="hasAnimationChannels">Reports usable channels with the existing selection contract.</param>
    /// <param name="cancellationToken">Cancels source boundaries and publication.</param>
    /// <param name="conversion">Retains conversion diagnostics and permits Granny 1's absent self-contained clip.</param>
    /// <param name="preparedGranny2Animation">An explicitly prevalidated Granny 2 tree, or null to use normal companion reading.</param>
    /// <param name="prepareGranny2Own">Optional native-only capability consuming own clips from the same parsed model; legacy callers omit it.</param>
    /// <param name="retainSourceProvenance">Hashes the already-read model for native preview provenance only.</param>
    /// <returns>Prepared content, or null for absent model geometry.</returns>
    /// <exception cref="InvalidDataException">The selected source generation or animation channels do not match.</exception>
    private static T? LoadCore<T>(string modelPath, bool animateOwnAnimation, string? animationPath,
        SourceReadFingerprint? content, Func<GrannyFile, GrannyFile?, SceneSourceProvenance?, T?> prepareGranny1,
        Func<Gr2TypeTree, Gr2TypeTree?, SceneSourceProvenance?, T?> prepareGranny2, Func<T, bool> hasAnimationChannels,
        bool conversion = false, Gr2TypeTree? preparedGranny2Animation = null,
        Func<Gr2TypeTree, IReadOnlyList<Gr2AnimationClip>, SceneSourceProvenance?, T?>? prepareGranny2Own = null,
        bool retainSourceProvenance = false, CancellationToken cancellationToken = default) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ValidateAnimationSelection(animateOwnAnimation, animationPath);
        var modelData = SourceFileRead.ReadAllBytes(modelPath,
            conversion ? Array.MaxLength : MaximumSourceBytes, content, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        // Hash the already consumed original model, never a texture/companion aggregate or a reopened file.
        var provenance = retainSourceProvenance
            ? new SceneSourceProvenance(Path.GetFileName(modelPath), Convert.ToHexStringLower(SHA256.HashData(modelData)))
            : null;
        cancellationToken.ThrowIfCancellationRequested();
        if (preparedGranny2Animation is not null && !Gr2Container.IsGranny2(modelData))
            throw new InvalidDataException($"Model '{Path.GetFileName(modelPath)}' is not a Granny 2 file.");
        if (Gr2Container.IsGranny2(modelData))
        {
            if (animateOwnAnimation && prepareGranny2Own is null)
            {
                if (conversion)
                    throw new InvalidDataException("--animate selects a self-contained Granny 1 animation and cannot be " +
                        "used with a Granny 2 model. Use --animation <clip.gr2> instead.");
                throw new ArgumentException("A Granny 2 animation must be selected explicitly with animationPath.",
                    nameof(animateOwnAnimation));
            }
            var modelTree = ParseGranny2(modelData, modelPath);
            if (animateOwnAnimation)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var declared = Gr2SourceAnimationSelection.DeclaredCount(modelTree, cancellationToken);
                if (declared is null)
                    throw new InvalidDataException("Self-contained Granny 2 animation requires a supported original root animation declaration.");
                if (declared == 0)
                    throw new InvalidDataException($"{Path.GetFileName(modelPath)} does not contain any self-contained Granny 2 animation clips.");
                var clips = Gr2AnimationReader.Read(modelTree);
                cancellationToken.ThrowIfCancellationRequested();
                if (clips.Count != declared)
                    throw new InvalidDataException("Not every declared self-contained Granny 2 animation was parsed; preview cannot omit a clip.");
                var own = prepareGranny2Own!(modelTree, clips, provenance);
                if (own is null || !hasAnimationChannels(own))
                    throw new InvalidDataException($"{Path.GetFileName(modelPath)} does not contain a native model with matching self-contained Granny 2 animation clips.");
                cancellationToken.ThrowIfCancellationRequested();
                return own;
            }
            var animationTree = preparedGranny2Animation ??
                (animationPath is null ? null : ReadGranny2Animation(animationPath, content, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            var prepared = prepareGranny2(modelTree, animationTree, provenance);
            if (animationPath is not null && (prepared is null || !hasAnimationChannels(prepared)))
                throw new InvalidDataException($"Animation '{Path.GetFileName(animationPath)}' has no channels matching " +
                    $"model '{Path.GetFileName(modelPath)}'.");
            cancellationToken.ThrowIfCancellationRequested();
            return prepared;
        }
        if (!conversion && !GrannyFile.IsGranny(modelData))
            throw new InvalidDataException($"{Path.GetFileName(modelPath)} is not a Granny 1 or Granny 2 file.");
        var modelFile = GrannyFile.Parse(modelData, Path.GetFileName(modelPath));
        cancellationToken.ThrowIfCancellationRequested();
        var animationFile = animationPath is null ? null : ReadGranny1Animation(animationPath, content, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = prepareGranny1(modelFile, animationFile, provenance);
        if ((!conversion && animateOwnAnimation || animationPath is not null) && (result is null || !hasAnimationChannels(result)))
            throw new InvalidDataException(animationPath is null
                ? $"{Path.GetFileName(modelPath)} does not contain a usable self-contained animation."
                : $"Animation '{Path.GetFileName(animationPath)}' has no usable channels matching model '{Path.GetFileName(modelPath)}'.");
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Uses the existing legacy Granny 1 composition over already parsed sources.</summary>
    private static LegacyModelDocument? BuildGranny1(GrannyFile model, GrannyFile? animation, string path,
        GrannyTextureLibrary textures, bool animate, string? animationPath, CancellationToken cancellationToken,
        bool includeSourceIdentity = true)
    {
        textures.ResetMaterialContext();
        var sourceIdentity = includeSourceIdentity ? Path.GetFullPath(path) : null;
        var animationSourceIdentity = includeSourceIdentity && animation is not null ? Path.GetFullPath(animationPath!) : null;
        return GrnModelBuilder.PrepareModel(model, Path.GetFileNameWithoutExtension(path),
            name => textures.Resolve(path, name, cancellationToken), animation is null && animate, sourceIdentity,
            animation, animationSourceIdentity,
            materialName => textures.ResolveMaterial(path, materialName, cancellationToken), cancellationToken)?.ToLegacyDocument(cancellationToken);
    }

    /// <summary>Preserves Granny 2 composition and texture fallback for both legacy and preview callers.</summary>
    /// <param name="model">Borrowed parsed model.</param><param name="animation">Explicit borrowed animation, if selected.</param>
    /// <param name="path">Original model path used for source-local revision and texture resolution.</param>
    /// <param name="textures">Borrowed installed-art resolver.</param><param name="animationPath">Original selected clip path.</param>
    /// <param name="cancellationToken">Cancels source evidence and prepared output work.</param>
    /// <param name="includeSourceIdentity">Retains the existing legacy conversion identity policy.</param>
    /// <param name="content">Optional fingerprint for the exact material-revision companion reads.</param>
    /// <returns>The same prepared source projected to the legacy document, or null without drawable geometry.</returns>
    private static LegacyModelDocument? BuildGranny2(Gr2TypeTree model, Gr2TypeTree? animation, string path,
        GrannyTextureLibrary textures, string? animationPath, CancellationToken cancellationToken,
        bool includeSourceIdentity = true, SourceReadFingerprint? content = null)
    {
        var sourceIdentity = includeSourceIdentity ? Path.GetFullPath(path) : null;
        var animationSourceIdentity = includeSourceIdentity && animation is not null ? Path.GetFullPath(animationPath!) : null;
        var clips = animation is null ? null : Gr2AnimationReader.Read(animation);
        return Gr2ModelBuilder.PrepareModel(model, Path.GetFileNameWithoutExtension(path),
            name => textures.Resolve(path, name, false, cancellationToken), sourceIdentity: sourceIdentity,
            sourceAnimations: clips, animationSourceIdentity: animationSourceIdentity, cancellationToken: cancellationToken,
            materialProfile: Gr2MaterialTextureProfile.Find(path, content, cancellationToken))?.ToLegacyDocument(cancellationToken);
    }

    /// <summary>Prepares own Granny 2 clips from the original model read, without treating it as a second external source.</summary>
    /// <param name="model">The same already parsed model containing the selected clips.</param>
    /// <param name="clips">Every parsed original clip in unchanged source order.</param>
    /// <param name="path">The original model path and source identity.</param>
    /// <param name="textures">The same source-bound texture resolver.</param>
    /// <param name="cancellationToken">Cancels preparation and publication.</param>
    /// <param name="content">Same-read fingerprint for exact material-revision companions.</param>
    /// <param name="sourceProvenance">Relative original identity and digest already computed by the loader.</param>
    /// <returns>A complete native scene, or null when the original source has no model geometry.</returns>
    /// <exception cref="NotSupportedException">The selected source requires a legacy approximation instead of native preparation.</exception>
    /// <exception cref="InvalidDataException">Some selected original clips cannot bind the model.</exception>
    private static ModelPreviewPreparation? PrepareOwnGranny2(Gr2TypeTree model,
        IReadOnlyList<Gr2AnimationClip> clips, string path, GrannyTextureLibrary textures,
        SourceReadFingerprint? content, SceneSourceProvenance? sourceProvenance, CancellationToken cancellationToken)
    {
        var prepared = AweMultitool.Core.Formats.Mesh.Sources.Gr2ModelAppearanceBuilder.Prepare(model,
            Path.GetFileNameWithoutExtension(path), name => textures.Resolve(path, name, false, cancellationToken),
            animations: clips, sourceIdentity: Path.GetFullPath(path), cancellationToken: cancellationToken,
            materialProfile: Gr2MaterialTextureProfile.Find(path, content, cancellationToken), sourceProvenance: sourceProvenance);
        if (prepared is null) return null;
        if (prepared.SharedScene is not { } scene)
            throw new NotSupportedException("Self-contained Granny 2 animation preview requires complete native scene preparation. " +
                string.Join("; ", prepared.Document?.NativePreviewLimitations ?? []));
        if (scene.Animations.Count != clips.Count)
            throw new InvalidDataException("Not every selected self-contained Granny 2 animation bound supported model channels; preview cannot omit a clip.");
        cancellationToken.ThrowIfCancellationRequested();
        return prepared;
    }

    /// <summary>Recognizes retained Shared motion or an explicitly timed held clip, preserving the legacy channel policy.</summary>
    private static bool HasPreparedAnimationChannels(ModelPreviewPreparation prepared) => prepared.SharedScene is { } scene
        ? scene.Animations.Any(clip => clip.TransformTracks.Count > 0 || clip.MatrixTracks.Count > 0 || clip.Clock is not null)
        : prepared.Document is { } legacy && HasAnimationChannels(legacy);

    /// <summary>Reads the explicitly selected Granny 1 animation through the existing source fingerprint owner.</summary>
    /// <param name="path">The selected source; no nearby file is substituted.</param>
    /// <param name="content">Optional shared fingerprint and cancellation for exact companion reads.</param>
    /// <param name="cancellationToken">Cancels bounded input reads and parsing boundaries independently of fingerprint creation.</param>
    /// <returns>The parsed same-generation source; clip validation belongs to the model builder.</returns>
    /// <exception cref="InvalidDataException">The selected bytes are not a Granny 1 container.</exception>
    private static GrannyFile ReadGranny1Animation(string path, SourceReadFingerprint? content, CancellationToken cancellationToken)
    {
        var data = SourceFileRead.ReadAllBytes(path, MaximumSourceBytes, content, cancellationToken);
        if (!GrannyFile.IsGranny(data))
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a Granny 1 file.");
        var file = GrannyFile.Parse(data, Path.GetFileName(path));
        cancellationToken.ThrowIfCancellationRequested();
        return file;
    }

    /// <summary>
    ///     Reads only enough structure to decide whether a source browser should offer the file as a
    ///     model. It does not decode geometry, textures, or animation curves.
    /// </summary>
    public static GrannyModelInfo Inspect(string path) => Inspect(path, CancellationToken.None);

    /// <summary>Inspects model structure under the current browser source's input budget and cancellation lifetime.</summary>
    /// <param name="path">The exact model or animation file to inspect.</param>
    /// <param name="cancellationToken">Cancels before opening, between bounded reads and around existing synchronous parsing.</param>
    /// <returns>Existing generation, model-presence and self-contained-animation classification.</returns>
    /// <exception cref="NotSupportedException">The encoded file exceeds MaximumSourceBytes.</exception>
    /// <exception cref="OperationCanceledException">The source was replaced or the caller canceled.</exception>
    public static GrannyModelInfo Inspect(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var data = SourceFileRead.ReadAllBytes(path, MaximumSourceBytes, cancellationToken: cancellationToken);
        if (Gr2Container.IsGranny2(data))
        {
            var tree = ParseGranny2(data, path);
            var info = new GrannyModelInfo(
                true,
                HasRenderableGranny2Binding(tree),
                Gr2SourceAnimationSelection.DeclaredCount(tree, cancellationToken) > 0);
            cancellationToken.ThrowIfCancellationRequested();
            return info;
        }

        if (!GrannyFile.IsGranny(data))
        {
            throw new InvalidDataException(
                $"{Path.GetFileName(path)} is not a Granny 1 or Granny 2 file.");
        }

        var file = GrannyFile.Parse(data, Path.GetFileName(path));
        cancellationToken.ThrowIfCancellationRequested();
        var records = file.Body?.Records ?? [];
        var bones = records.Count(static record => record.Code == GrnBone);
        var tracks = records.Count(static record => record.Code == GrnTrack);
        var hasModel = bones > 0 &&
                       records.Any(static record => record.Code == GrnGeometry) &&
                       records.Any(static record => record.Code == GrnBinding) &&
                       records.Any(static record => record.Code == GrnSurface);
        cancellationToken.ThrowIfCancellationRequested();
        return new GrannyModelInfo(
            false,
            hasModel,
            hasModel && tracks == bones);
    }

    /// <summary>Reads and validates an explicit Granny 2 animation without rebuilding the selected model.</summary>
    /// <param name="animationPath">The exact selected animation file.</param>
    /// <param name="content">Optional same-read fingerprint.</param>
    /// <param name="cancellationToken">Cancels bounded input reads and checks existing parser boundaries.</param>
    /// <param name="maximumBytes">The caller's existing encoded-input limit; interactive callers retain 512 MiB.</param>
    /// <param name="qualifyEmptyAnimation">Whether an empty-animation error includes its source name or leaves naming to the caller.</param>
    /// <returns>The parsed same-generation source with at least one animation clip.</returns>
    /// <exception cref="FileNotFoundException">The selected animation file is absent.</exception>
    /// <exception cref="InvalidDataException">The selected source is not Granny 2 or contains no clips.</exception>
    internal static Gr2TypeTree ReadGranny2Animation(string animationPath, SourceReadFingerprint? content,
        CancellationToken cancellationToken, int maximumBytes = MaximumSourceBytes, bool qualifyEmptyAnimation = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(animationPath))
            throw new FileNotFoundException("The selected Granny 2 animation file was not found.", animationPath);
        var animationData = SourceFileRead.ReadAllBytes(animationPath, maximumBytes, content, cancellationToken);
        if (!Gr2Container.IsGranny2(animationData))
            throw new InvalidDataException($"{Path.GetFileName(animationPath)} is not a Granny 2 file.");
        var animationTree = ParseGranny2(animationData, animationPath);
        cancellationToken.ThrowIfCancellationRequested();
        if (Gr2AnimationReader.Read(animationTree).Count == 0)
            throw new InvalidDataException(qualifyEmptyAnimation
                ? $"{Path.GetFileName(animationPath)} does not contain any Granny 2 animation clips."
                : "does not contain any Granny 2 animation clips.");
        cancellationToken.ThrowIfCancellationRequested();
        return animationTree;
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

    /// <summary>Finds the same nearest source-art root while honoring the model request lifetime.</summary>
    /// <param name="modelPath">The selected model whose containing directories are inspected.</param>
    /// <param name="cancellationToken">Cancels between directory probes.</param>
    /// <returns>The nearest recognized root, or the original containing directory.</returns>
    private static string FindInstallRoot(string modelPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = new FileInfo(Path.GetFullPath(modelPath)).Directory;
        var fallback = directory?.FullName ?? ".";
        for (var current = directory; current is not null; current = current.Parent)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
