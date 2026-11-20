// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Catalog;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reads original little-endian Granny 2 revision 6 inputs using the existing full model/rig/animation producer.</summary>
/// <remarks>Inspection preserves complete placements and encoded texture constituents without choosing a decoded material.</remarks>
public sealed class Gr2ModelSourceReader : IModelSourceReader, IModelSourceFormatMetadataProvider
{
    private static ReadOnlySpan<byte> Magic => [0xb8, 0x67, 0xb0, 0xca, 0xf8, 0x6d, 0xb1, 0x0f,
        0x84, 0x72, 0x8c, 0x7e, 0x5e, 0x19, 0x00, 0x1e];

    /// <inheritdoc />
    public string FormatId => "awt.gr2";
    /// <inheritdoc />
    public bool SupportsInspectionWithoutPixelDecoding => true;

    /// <summary>The registered reader's exact revision coverage and unresolved physical-unit policy.</summary>
    public ModelSourceFormatMetadata FormatMetadata => AweModelFormatMetadata.Gr2;

    /// <summary>Recognizes the original signature and supported header format/revision from bounded content.</summary>
    public ModelProbeResult Probe(ModelSourceCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var bytes = candidate.Content;
        if (!bytes.StartsWith(Magic)) return ModelProbeResult.NotAModel;
        var supported = bytes.Length >= 0x58 && BinaryPrimitives.ReadUInt32LittleEndian(bytes[0x14..]) == 0 &&
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[0x20..]) == 6;
        return new(supported ? ModelProbeKind.Supported : ModelProbeKind.Unsupported, ModelProbeConfidence.Confirmed,
            new ModelProbeEvidence(0, Math.Min(bytes.Length, 0x58), "Granny 2 little-endian magic, header format and revision"),
            supported ? null : "Only complete little-endian Granny 2 header format 0, revision 6 is implemented.");
    }

    /// <summary>Consumes the original retained input and optional explicit same-generation animation exactly once.</summary>
    /// <returns>An owned scene retaining complete model placements, supported clip channels and independent native source tables.</returns>
    /// <exception cref="NotSupportedException">The purpose, expanded/source budget or existing native representation is unsupported.</exception>
    public ModelReadResult Read(ModelSourceItem item, ModelReadContext context, CancellationToken cancellationToken)
    {
        try
        {
            return ReadModel(item, context, cancellationToken);
        }
        catch (Gr2AnimationBudgetExceededException failure) when
            (context.CacheScope is AseModelReadCache { ConversionMemoryPlan: { BoundDecode: true } plan })
        {
            throw new ModelConversionMemoryBudgetException(failure.Message, failure, plan.PrepareRetry);
        }
    }

    private ModelReadResult ReadModel(ModelSourceItem item, ModelReadContext context, CancellationToken cancellationToken)
    {
        var units = GrannyModelSourceRead.Validate(item, context, cancellationToken);
        BfbbOutfitModelSource.ValidateOptions(context);
        var cache = context.CacheScope as AseModelReadCache;
        var memoryPlan = cache?.PreviewMemoryPlan;
        var footprint = memoryPlan?.Require(item) ?? cache?.ConversionMemoryPlan?.Model;
        footprint?.ValidateIdentity(item);
        var bytes = GrannyModelSourceRead.ReadBytes(context.Input, cancellationToken, footprint);
        var source = GrannyModelSourceRead.ParseGr2(bytes, item.Reference.Path, cancellationToken,
            footprint?.ExpandedBytes ?? GrannyModelSourceRead.MaximumExpandedBytes);
        var materialProfile = Gr2MaterialTextureProfile.Find(context, cancellationToken);
        var textures = new GrannyModelSourceTextures(context, allowSiblingFallback: false, cancellationToken);
        using var localTextures = cache is null ? textures : null;
        cache?.RetainGrannyTextures(textures);
        ModelReadResult completed;
        try
        {
            completed = PrepareBase(item, context, source, bytes, units, textures, materialProfile,
                cache?.InitialIdleUnavailable != true, cancellationToken);
        }
        catch (Exception failure) when (memoryPlan?.AdmissionFailed != true &&
            cache is { UseInitialIdle: true, InitialIdleUnavailable: false } && !textures.IsRetired &&
            failure is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            cache.InitialIdleUnavailable = true;
            completed = PrepareBase(item, context, source, bytes, units, textures, materialProfile, false, cancellationToken);
        }
        // Validate the exact standalone base before composition changes its format, provenance or clip count.
        if (cache?.InitialAppearanceBinding is { } binding &&
            !Gr2ModelIdleBinding.AdmitsSourceModel(binding, completed.Document, cancellationToken))
            throw new InvalidDataException("The model does not retain the measured Granny 2 initial actor identity.");
        // A required authored outfit must never be swallowed by the optional idle's rest fallback.
        return BfbbOutfitModelSource.Apply(completed, context, cancellationToken);
    }

    /// <summary>Prepares a selected clip or rest pose from the same already-read original model.</summary>
    private ModelReadResult PrepareBase(ModelSourceItem item, ModelReadContext context, Gr2TypeTree source,
        byte[] bytes, SceneUnits units, GrannyModelSourceTextures textures, Gr2MaterialTextureProfile? materialProfile,
        bool readAnimation, CancellationToken cancellationToken)
    {
        var cache = context.CacheScope as AseModelReadCache;
        var own = readAnimation && GrannyModelSourceOptions.OwnAnimation(context);
        var census = GrannyModelSourceRead.CensusGr2(source, cancellationToken);
        var animationItem = readAnimation ? GrannyModelSourceOptions.ResolveAnimation(context, cancellationToken) : null;
        byte[]? animationBytes = null;
        Gr2TypeTree? animation = null;
        IReadOnlyList<Gr2AnimationClip>? clips = null;
        if (animationItem is not null)
        {
            var conversionPlan = cache?.ConversionMemoryPlan;
            var animationFootprint = cache?.PreviewMemoryPlan?.Require(animationItem) ?? conversionPlan?.Animation;
            animationBytes = GrannyModelSourceRead.ReadCompanion(animationItem, cancellationToken, animationFootprint, cache);
            if (conversionPlan is not null)
                (animation, clips) = conversionPlan.ReadAnimation(animationBytes, animationItem.Reference.Path, cancellationToken);
            else
            {
                animation = GrannyModelSourceRead.ParseGr2(animationBytes, animationItem.Reference.Path, cancellationToken,
                    animationFootprint?.ExpandedBytes ?? GrannyModelSourceRead.MaximumExpandedBytes);
                clips = Gr2AnimationReader.Read(animation);
            }
        }
        else if (own)
            clips = Gr2AnimationReader.Read(source);
        if (clips is { Count: 0 }) throw new InvalidDataException("The selected Granny 2 source contains no supported animation clips.");
        var selection = Gr2SourceAnimationSelection.Capture(source, context, own, clips?.Count ?? 0, census, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var name = Path.GetFileNameWithoutExtension(item.Reference.Path);
        var document = context.Purpose == ModelReadPurpose.Inspection
            ? Gr2ModelAppearanceBuilder.Inspect(source, name, textures.Inspect, clips,
                item.Reference.ToString(), animationItem?.Reference.ToString(), materialProfile, cancellationToken)
            : Gr2ModelAppearanceBuilder.Build(source, name,
                textures.Resolve, animations: clips, sourceIdentity: item.Reference.ToString(),
                animationSourceIdentity: animationItem?.Reference.ToString(), cancellationToken: cancellationToken,
                materialProfile: materialProfile);
        if (document is null)
            throw new InvalidDataException("The Granny 2 source has no supported model geometry; animation-only inputs require an explicit model.");
        if (clips is not null && document.Animations.Count != clips.Count)
            throw new InvalidDataException("Not every selected Granny 2 animation bound supported model channels; conversion cannot silently omit a clip.");
        var animationStates = animation is null ? null : Gr2AppearanceMetadata.Capture(source, animation,
            item.Reference.ToString(), animationItem!.Reference.ToString(), cancellationToken)
            .Skip(1 + source.File.Container.Sections.Count);
        if (cache is { UseInitialIdle: true, InitialIdleUnavailable: false } && document.Animations.Count != 1)
            throw new InvalidDataException("A registered Granny initial idle must prepare one exact clip.");
        return GrannyModelSourceRead.Complete(FormatId, document, bytes, census, context, units, textures,
            animationItem, animationBytes, animationStates, cancellationToken, selection);
    }
}
