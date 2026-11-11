// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models.Catalog;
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
        var units = GrannyModelSourceRead.Validate(item, context, cancellationToken);
        BfbbOutfitModelSource.ValidateOptions(context);
        var own = GrannyModelSourceOptions.OwnAnimation(context);
        var memoryPlan = (context.CacheScope as AseModelReadCache)?.PreviewMemoryPlan;
        var footprint = memoryPlan?.Require(item);
        var bytes = GrannyModelSourceRead.ReadBytes(context.Input, cancellationToken, footprint);
        var source = GrannyModelSourceRead.ParseGr2(bytes, item.Reference.Path, cancellationToken,
            footprint?.ExpandedBytes ?? GrannyModelSourceRead.MaximumExpandedBytes);
        var census = GrannyModelSourceRead.CensusGr2(source, cancellationToken);
        var animationItem = GrannyModelSourceOptions.ResolveAnimation(context, cancellationToken);
        byte[]? animationBytes = null;
        Gr2TypeTree? animation = null;
        if (animationItem is not null)
        {
            var animationFootprint = memoryPlan?.Require(animationItem);
            animationBytes = GrannyModelSourceRead.ReadCompanion(animationItem, cancellationToken, animationFootprint);
            animation = GrannyModelSourceRead.ParseGr2(animationBytes, animationItem.Reference.Path, cancellationToken,
                animationFootprint?.ExpandedBytes ?? GrannyModelSourceRead.MaximumExpandedBytes);
        }
        var clips = own || animation is not null ? Gr2AnimationReader.Read(animation ?? source) : null;
        if (clips is { Count: 0 }) throw new InvalidDataException("The selected Granny 2 source contains no supported animation clips.");
        var selection = Gr2SourceAnimationSelection.Capture(source, context, own, clips?.Count ?? 0, census, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        using var textures = new GrannyModelSourceTextures(context, allowSiblingFallback: false, cancellationToken);
        var materialProfile = Gr2MaterialTextureProfile.Find(context, cancellationToken);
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
        var completed = GrannyModelSourceRead.Complete(FormatId, document, bytes, census, context, units, textures,
            animationItem, animationBytes, animationStates, cancellationToken, selection);
        return BfbbOutfitModelSource.Apply(completed, context, cancellationToken);
    }
}
