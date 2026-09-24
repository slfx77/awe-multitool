using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Prepares existing model formats once for native previews, thumbnails and deferred export.</summary>
/// <remarks>Source leases, resolver ownership and worker scheduling remain with the caller.
/// Preparation neither creates a browser/session nor changes discovery or animation selection policy.</remarks>
internal static class ModelPreviewBuilder
{
    /// <summary>Runs the selected parser and existing companion resolution without requiring a GLB writer.</summary>
    /// <param name="request">Immutable source identity, display label and format-specific choices.</param>
    /// <param name="textures">Borrowed source-bound game texture resolver.</param>
    /// <param name="grannyTextures">Borrowed source-bound Granny texture resolver.</param>
    /// <param name="companions">Borrowed ASE companion index used to select the existing texture donor.</param>
    /// <param name="cancellationToken">Source/request cancellation checked around parsing and during shared GLB import.</param>
    /// <returns>Owned in-memory model data or validated direct GLB bytes, with the original writer deferred.</returns>
    /// <exception cref="InvalidDataException">A parser rejects the source or the GLB header is invalid.</exception>
    /// <exception cref="InvalidOperationException">The requested model source is unsupported.</exception>
    /// <exception cref="OperationCanceledException">The request is canceled before publication.</exception>
    internal static ModelPreviewPreparation Prepare(ModelPreviewRequest request,
        GameTextureLibrary? textures = null, GrannyTextureLibrary? grannyTextures = null,
        AseCompanionIndex? companions = null, CancellationToken cancellationToken = default)
        => PrepareCore(request, textures, grannyTextures, companions, null, cancellationToken);

    /// <summary>Prepares cached artwork using private resolver state and fingerprints the exact bytes read before decoding.</summary>
    /// <param name="request">The captured model occurrence and options.</param>
    /// <param name="root">Installed catalog root, or null to use the existing independently opened model's source-root policy.</param>
    /// <param name="cancellationToken">Cancellation checked around source reads, hashing and preparation.</param>
    /// <returns>Prepared content and complete read identity, with a verified idle role when available.</returns>
    /// <remarks>Every call re-resolves companions before cache lookup, including missing or corrupt candidates.
    /// Resolver caches are scoped to this call. No input bytes or parsed donors survive except the owned model.
    /// Hashing captures exact consumed bytes; it does not claim an atomic snapshot of concurrent external writes.</remarks>
    /// <remarks>Verified idle registrations supply a separate animation only for a selected model in the same
    /// authored class. They never substitute animation-only geometry for the selected source. An unavailable
    /// automatic clip retains the source rest model with explicit metadata; explicit caller errors still propagate.</remarks>
    internal static ModelThumbnailPreparation PrepareThumbnail(ModelPreviewRequest request, string? root,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (root is not null) ArgumentException.ThrowIfNullOrWhiteSpace(root);
        cancellationToken.ThrowIfCancellationRequested();
        using var content = new SourceReadFingerprint(cancellationToken);
        GameTextureLibrary? textures = null;
        if (request.Source == ModelSource.Ase)
            textures = root is null ? GameTextureLibrary.ForFile(request.Path, content) : new GameTextureLibrary(root, content: content);
        var grannyTextures = root is not null && request.Source is ModelSource.Granny1 or ModelSource.Granny2
            ? new GrannyTextureLibrary(root, content) : null;
        var companions = request.Source == ModelSource.Ase
            ? new AseCompanionIndex(Path.GetDirectoryName(Path.GetFullPath(request.Path))!, content: content) : null;
        GamAnimationBinding? idle = null;
        var selected = request with { PrepareNativeGlb = true };
        if (request.Source == ModelSource.Granny1 && !request.AnimateOwnAnimation)
        {
            idle = request.AnimationPath is { } explicitClip
                ? GamClassTable.FindVerifiedIdle(explicitClip, content, cancellationToken)
                : GamClassTable.FindVerifiedIdleForModel(request.Path, content, cancellationToken);
            if (idle is not null && request.AnimationPath is null)
                selected = selected with { AnimationPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(request.Path))!, idle.Registration.File) };
        }
        var automaticIdle = idle is not null && request.AnimationPath is null;
        ModelPreviewPreparation prepared;
        string? unavailable = null;
        try
        {
            prepared = PrepareCore(selected, textures, grannyTextures, companions, content, cancellationToken);
        }
        catch (Exception exception) when (automaticIdle && exception is IOException or InvalidDataException or
            UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            unavailable = selected.AnimationPath;
            idle = null;
            prepared = PrepareCore(request with { PrepareNativeGlb = true }, textures, grannyTextures,
                companions, content, cancellationToken);
        }
        return new ModelThumbnailPreparation(prepared, content.Complete(), idle, unavailable);
    }

    /// <summary>Runs the unchanged format interpretation with optional shared same-read identity tracking.</summary>
    /// <param name="request">The captured source and format options.</param>
    /// <param name="textures">Borrowed ASE texture resolver.</param>
    /// <param name="grannyTextures">Borrowed Granny texture resolver.</param>
    /// <param name="companions">Borrowed ASE donor resolver.</param>
    /// <param name="content">Optional fingerprint shared by every resolver in this preparation.</param>
    /// <param name="cancellationToken">Existing source and operation cancellation.</param>
    /// <returns>Owned model content or validated raw GLB with the original writer deferred.</returns>
    private static ModelPreviewPreparation PrepareCore(ModelPreviewRequest request,
        GameTextureLibrary? textures, GrannyTextureLibrary? grannyTextures,
        AseCompanionIndex? companions, SourceReadFingerprint? content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        LegacyModelDocument? document;
        var frames = 1;
        var path = request.Path;
        switch (request.Source)
        {
            case ModelSource.Ase:
                var scene = AseParser.ParseFile(path, content);
                var donor = companions?.FindDonor(scene, path);
                var appearance = AseModelAppearanceBuilder.Build(scene, textures, donor, cancellationToken);
                frames = scene.Objects.Where(obj => obj.Frames.Count > 1)
                    .Select(obj => obj.Frames.Count).DefaultIfEmpty(1).Max();
                return ModelPreviewPreparation.FromScene(appearance, frames, cancellationToken);
            case ModelSource.Shape:
                using (var source = OmSceneSource.Open(path, content, cancellationToken))
                {
                    var shape = request.OmtDirectoryOrdinal is { } ordinal
                        ? SelectOmtOccurrence(source, ordinal, request.ChunkId)
                        : source.Entries.FirstOrDefault(entry => entry.Directory == OmtFile.ShapeType && entry.Id == request.ChunkId);
                    if (shape is null)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return new ModelPreviewPreparation(null, 1);
                    }
                    var identity = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"{Path.GetFullPath(path)}/omt-shape:{source.GetOrdinal(shape)}");
                    var prepared = OmtModelAppearanceBuilder.BuildShape(source, shape, request.DisplayName,
                        request.IncludeCollision, identity, cancellationToken);
                    return ModelPreviewPreparation.FromScene(prepared, 1, cancellationToken);
                }
            case ModelSource.Granny1:
            case ModelSource.Granny2:
                document = grannyTextures is null
                    ? GrannyModelLoader.Load(path, request.AnimateOwnAnimation, request.AnimationPath, content, cancellationToken)
                    : GrannyModelLoader.Load(path, grannyTextures, request.AnimateOwnAnimation, request.AnimationPath, content, cancellationToken);
                if (document is null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return new ModelPreviewPreparation(null, 1);
                }
                frames = AnimationFrameCount(document);
                break;
            case ModelSource.Glb:
                var sourceGlb = SourceFileRead.ReadAllBytes(path, content);
                ValidateGlb(sourceGlb, path);
                cancellationToken.ThrowIfCancellationRequested();
                return request.PrepareNativeGlb
                    ? ModelPreviewPreparation.FromGlb(sourceGlb, request.DisplayName, path, cancellationToken)
                    : new ModelPreviewPreparation(null, 1, sourceGlb);
            default:
                throw new InvalidOperationException($"Unsupported model source {request.Source}.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new ModelPreviewPreparation(document, frames);
    }

    /// <summary>Rejects stale occurrence selections before reading a different shape with an equal database identifier.</summary>
    /// <param name="source">The newly retained original directory for this preparation.</param>
    /// <param name="ordinal">The all-entry ordinal captured before sorting or filtering.</param>
    /// <param name="chunkId">The browser's corresponding ID, when nonnegative, used as an additional stale-selection guard.</param>
    /// <returns>The exact original occurrence belonging to this source snapshot.</returns>
    /// <exception cref="InvalidDataException">The original position no longer identifies the captured shape.</exception>
    private static AweMultitool.Core.Formats.Archives.ArchiveEntry SelectOmtOccurrence(OmSceneSource source, int ordinal, int chunkId)
    {
        if ((uint)ordinal >= (uint)source.Entries.Count || source.Entries[ordinal].Directory != OmtFile.ShapeType ||
            chunkId >= 0 && source.Entries[ordinal].Id != chunkId)
            throw new InvalidDataException("The captured OMT shape occurrence no longer matches its original directory position.");
        return source.Entries[ordinal];
    }

    /// <summary>Preserves the longest existing skeletal TRS or matrix track count, with one frame when no tracks exist.</summary>
    /// <param name="document">The model returned by the existing Granny reader.</param>
    /// <returns>The original animation frame-count convention used by preview details.</returns>
    private static int AnimationFrameCount(LegacyModelDocument document) =>
        document.SkeletalAnimations
            .SelectMany(clip => clip.Tracks.Select(track => track.Times.Count)
                .Concat(clip.MatrixTracks.Select(track => track.Times.Count)))
            .DefaultIfEmpty(1)
            .Max();

    /// <summary>Checks the existing glTF 2 binary header contract before retaining original bytes.</summary>
    /// <param name="data">Complete source bytes, without rewriting chunks or padding.</param>
    /// <param name="path">The source path used only to identify a rejected file.</param>
    /// <exception cref="InvalidDataException">The header, version or declared length is invalid.</exception>
    private static void ValidateGlb(byte[] data, string path)
    {
        const uint Magic = 0x46546c67;
        if (data.Length < 12 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != data.Length)
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a valid glTF 2 binary.");
    }
}
