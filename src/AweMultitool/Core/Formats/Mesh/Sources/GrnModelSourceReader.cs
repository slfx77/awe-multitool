// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Catalog;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reads original Granny 1 occurrences into the maintained complete appearance and independent native source state.</summary>
/// <remarks>Inspection retains encoded candidates and unresolved material preparation; conversion keeps the existing decoded appearance.</remarks>
public sealed class GrnModelSourceReader : IModelSourceReader, IModelSourceFormatMetadataProvider
{
    /// <inheritdoc />
    public string FormatId => "awt.grn";
    /// <inheritdoc />
    public bool SupportsInspectionWithoutPixelDecoding => true;

    /// <summary>The registered reader's exact revision coverage and unresolved physical-unit policy.</summary>
    public ModelSourceFormatMetadata FormatMetadata => AweModelFormatMetadata.Grn;

    /// <summary>Recognizes the original fixed-offset Granny 1 signature independently of filename extensions.</summary>
    public ModelProbeResult Probe(ModelSourceCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var bytes = candidate.Content;
        if (bytes.Length < 0x44 || BinaryPrimitives.ReadUInt32LittleEndian(bytes[0x40..]) != GrannyFile.Magic)
            return ModelProbeResult.NotAModel;
        var supported = bytes.Length >= 0x60;
        return new(supported ? ModelProbeKind.Supported : ModelProbeKind.Unsupported, ModelProbeConfidence.Confirmed,
            new ModelProbeEvidence(0x40, Math.Min(bytes.Length - 0x40, 0x20), "Granny 1 fixed-offset header signature"),
            supported ? null : "The Granny 1 header is truncated.");
    }

    /// <summary>Parses one borrowed model, explicitly selected animation and source-owned companions without reopening the input.</summary>
    /// <returns>A complete owned scene and independent source census; no source, parser or callback survives the read.</returns>
    /// <exception cref="NotSupportedException">The read purpose, source budgets or existing appearance behavior are unsupported.</exception>
    public ModelReadResult Read(ModelSourceItem item, ModelReadContext context, CancellationToken cancellationToken)
    {
        var units = GrannyModelSourceRead.Validate(item, context, cancellationToken);
        BfbbOutfitModelSource.RejectForOtherFormat(context);
        var own = GrannyModelSourceOptions.OwnAnimation(context);
        var bytes = GrannyModelSourceRead.ReadBytes(context.Input, cancellationToken);
        var census = GrannyModelSourceRead.CensusGrn(bytes, cancellationToken);
        var source = GrannyFile.Parse(bytes, item.Reference.Path);
        cancellationToken.ThrowIfCancellationRequested();
        var animationItem = GrannyModelSourceOptions.ResolveAnimation(context, cancellationToken);
        byte[]? animationBytes = null;
        GrannyFile? animation = null;
        if (animationItem is not null)
        {
            animationBytes = GrannyModelSourceRead.ReadCompanion(animationItem, cancellationToken);
            GrannyModelSourceRead.CensusGrn(animationBytes, cancellationToken);
            animation = GrannyFile.Parse(animationBytes, animationItem.Reference.Path);
        }
        if ((own || animation is not null) && GrnAnimation.Decode(animation ?? source,
                Path.GetFileNameWithoutExtension((animationItem ?? item).Reference.Path)) is null)
            throw new InvalidDataException("The selected Granny 1 source has no complete supported animation tracks.");
        cancellationToken.ThrowIfCancellationRequested();
        var singleTexture = source.Body is { } body && GrnModelBuilder.TryReadModelTables(body,
            body.OfCode(0x0506).Count(), out var tables, cancellationToken) && tables.Textures.Length <= 1;
        using var textures = new GrannyModelSourceTextures(context, singleTexture, cancellationToken);
        var name = Path.GetFileNameWithoutExtension(item.Reference.Path);
        ModelDocument? document;
        if (context.Purpose == ModelReadPurpose.Inspection)
            document = GrnModelAppearanceBuilder.Inspect(source, animation, name, textures.Inspect, own,
                item.Reference.ToString(), animationItem?.Reference.ToString(), cancellationToken: cancellationToken, resolveMaterial: textures.ResolveMaterial);
        else if (animation is null)
            document = GrnModelAppearanceBuilder.Build(source, name, textures.Resolve, own,
                item.Reference.ToString(), cancellationToken: cancellationToken, resolveMaterial: textures.ResolveMaterial);
        else
            document = GrnModelAppearanceBuilder.Build(source, animation, name, textures.Resolve, item.Reference.ToString(),
                animationItem!.Reference.ToString(), cancellationToken: cancellationToken, resolveMaterial: textures.ResolveMaterial);
        if (document is null)
            throw new InvalidDataException("The Granny 1 source has no complete supported model geometry; animation-only inputs require an explicit model.");
        if ((own || animation is not null) && document.Animations.Count == 0)
            throw new InvalidDataException("The selected Granny 1 animation did not bind any supported model channels.");
        return GrannyModelSourceRead.Complete(FormatId, document, bytes, census, context, units, textures,
            animationItem, animationBytes, null, cancellationToken);
    }
}
