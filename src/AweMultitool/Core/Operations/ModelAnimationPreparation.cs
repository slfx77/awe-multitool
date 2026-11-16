// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Core.Operations;

/// <summary>Complete source-independent appearance preparation, published only after its caller retires source readers.</summary>
/// <param name="Model">Owned in-memory geometry, clips and images prepared by the existing reader.</param>
/// <param name="ReaderOptions">The exact retained-source export options, or null for the physical reader path.</param>
internal sealed record ModelAnimationPreparation(ModelPreviewPreparation Model,
    IReadOnlyDictionary<string, string>? ReaderOptions)
{
    /// <summary>Validates an explicit animation through actual model preparation without touching any presented selection.</summary>
    /// <param name="request">The immutable explicit clip and selected model; own/default/bind modes remain separate.</param>
    /// <param name="physicalRoot">The current folder companion root, or null for the existing direct-file root policy.</param>
    /// <param name="retainedSource">Optional same-choice source request borrowed under the caller's lease and read lifetime.</param>
    /// <param name="initialAppearance">Whether the retained request uses the existing qualified complete actor operation.</param>
    /// <param name="cancellationToken">Cancels reads and preparation before the caller may publish a result.</param>
    /// <returns>One complete preparation suitable for preview and export without decoding a second time.</returns>
    /// <exception cref="ArgumentException">The request is not an explicit Granny animation or lacks retained explicit reader options.</exception>
    /// <remarks>Cost and memory are those of the existing selected reader and complete appearance preparation, plus O(1)
    /// result storage. No source owner is acquired here. The caller retains failed read/cache owners before releasing its lease.
    /// Reader failures and cancellation propagate without invoking a UI callback or changing an earlier preparation.</remarks>
    internal static Task<ModelAnimationPreparation> CreateAsync(ModelPreviewRequest request, string? physicalRoot,
        ArchiveModelPreviewRequest? retainedSource, bool initialAppearance, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Source is not (ModelSource.Granny1 or ModelSource.Granny2) ||
            string.IsNullOrWhiteSpace(request.AnimationPath) || request.AnimateOwnAnimation || request.ExplicitBindPose ||
            (initialAppearance && retainedSource is null))
        {
            throw new ArgumentException("An animation choice requires an explicit Granny clip and its original reader route.", nameof(request));
        }
        if (retainedSource is not null &&
            (!retainedSource.ReaderOptions.TryGetValue(GrannyModelSourceOptions.AnimationSourceOption, out var source) ||
             string.IsNullOrWhiteSpace(source)))
        {
            throw new ArgumentException("The retained request must contain the explicitly selected animation.", nameof(retainedSource));
        }
        return PrepareAsync(request, physicalRoot, retainedSource, initialAppearance, null, cancellationToken);
    }

    /// <summary>Prepares an explicit outfit or source-default restoration without changing the presented appearance.</summary>
    /// <param name="request">The exact Granny 2 model with its unchanged animation selection and candidate outfit.</param>
    /// <param name="physicalRoot">The existing physical companion root for a non-actor default restoration.</param>
    /// <param name="retainedSource">The captured source request; required for an explicit outfit or qualified initial actor.</param>
    /// <param name="initialAppearance">Whether to retain the existing source-qualified complete actor policy.</param>
    /// <param name="memoryGate">Optional existing observation seam; null preserves production memory admission.</param>
    /// <param name="cancellationToken">Cancels candidate reads and preparation before publication.</param>
    /// <returns>Owned model content and the exact export options after the existing reader has completed.</returns>
    /// <exception cref="ArgumentException">The request cannot use the captured Granny 2 outfit/default reader route.</exception>
    /// <remarks>Like explicit animation preparation, this does not acquire or retire the source owner's lease.
    /// Actual outfit compatibility and default-appearance admission remain the existing readers' responsibility.</remarks>
    internal static Task<ModelAnimationPreparation> CreateOutfitAsync(ModelPreviewRequest request, string? physicalRoot,
        ArchiveModelPreviewRequest? retainedSource, bool initialAppearance, ModelMemoryGate? memoryGate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Source != ModelSource.Granny2 ||
            ((initialAppearance || request.BfbbOutfitSource is not null) && retainedSource is null) ||
            request.BfbbOutfitSource != retainedSource?.ReaderOptions.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitSourceOption) ||
            request.BfbbOutfitOccurrence != retainedSource?.ReaderOptions.GetValueOrDefault(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption))
        {
            throw new ArgumentException("An outfit choice requires its exact Granny 2 source and reader options.", nameof(request));
        }
        return PrepareAsync(request, physicalRoot, retainedSource, initialAppearance, memoryGate, cancellationToken);
    }

    /// <summary>Reuses the selected reader and retains only owned geometry, clips, images and export options.</summary>
    /// <param name="request">The immutable appearance request.</param><param name="physicalRoot">Existing physical companion root.</param>
    /// <param name="retainedSource">Optional exact retained reader input.</param><param name="initialAppearance">Existing initial-actor policy.</param>
    /// <param name="memoryGate">Optional existing memory observation seam.</param><param name="cancellationToken">Candidate lifetime.</param>
    /// <returns>The complete source-independent result, with no publication callback or native renderer.</returns>
    private static Task<ModelAnimationPreparation> PrepareAsync(ModelPreviewRequest request, string? physicalRoot,
        ArchiveModelPreviewRequest? retainedSource, bool initialAppearance, ModelMemoryGate? memoryGate,
        CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ModelAnimationPreparation result;
            if (retainedSource is null)
            {
                result = new(ModelPreviewBuilder.Prepare(request,
                    grannyTextures: physicalRoot is null ? null : new GrannyTextureLibrary(physicalRoot),
                    cancellationToken: cancellationToken), null);
            }
            else if (initialAppearance)
            {
                var appearance = memoryGate is null
                    ? await AweOperations.PrepareArchiveModelThumbnailAsync(retainedSource, cancellationToken).ConfigureAwait(false)
                    : await new ArchiveModelThumbnailOperation(memoryGate).ExecuteAsync(retainedSource, cancellationToken).ConfigureAwait(false);
                result = new(appearance.Model,
                    GrannyConversionSelection.CapturePreparedAppearance(retainedSource.ReaderOptions, appearance));
            }
            else
            {
                var model = memoryGate is null
                    ? await AweOperations.PrepareArchiveModelPreviewAsync(retainedSource, cancellationToken).ConfigureAwait(false)
                    : await ArchiveModelPreviewOperation.PrepareAsync(retainedSource, cancellationToken, memoryGate: memoryGate).ConfigureAwait(false);
                result = new(model, retainedSource.ReaderOptions);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }, cancellationToken);
    }
}
