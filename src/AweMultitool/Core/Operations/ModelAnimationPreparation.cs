// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.Core.Operations;

/// <summary>Complete source-independent animation preparation, published only after its caller retires source readers.</summary>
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
                var appearance = await AweOperations.PrepareArchiveModelThumbnailAsync(retainedSource, cancellationToken).ConfigureAwait(false);
                result = new(appearance.Model,
                    GrannyConversionSelection.CapturePreparedAppearance(retainedSource.ReaderOptions, appearance));
            }
            else
            {
                result = new(await AweOperations.PrepareArchiveModelPreviewAsync(retainedSource, cancellationToken).ConfigureAwait(false),
                    retainedSource.ReaderOptions);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }, cancellationToken);
    }
}
