// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Catalog;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reads one exact OMT shape and its in-container materials and canvases directly into Shared source contracts.</summary>
public sealed class OmtModelSourceReader : IModelSourceReader, IModelSourceFormatMetadataProvider
{
    /// <inheritdoc />
    public string FormatId => "awt.omt";
    /// <inheritdoc />
    public bool SupportsInspectionWithoutPixelDecoding => true;

    /// <summary>The registered reader's exact revision coverage and unresolved physical-unit policy.</summary>
    public ModelSourceFormatMetadata FormatMetadata => AweModelFormatMetadata.Omt;

    /// <summary>Recognizes container signatures independently of names, leaving bounded directory admission to the full read.</summary>
    public ModelProbeResult Probe(ModelSourceCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var bytes = candidate.Content;
        if (bytes.Length < 4 || !(bytes[..4].SequenceEqual("0MF2"u8) ||
            bytes[..4].SequenceEqual("0MFS"u8) || bytes[..4].SequenceEqual("0MF3"u8)))
            return ModelProbeResult.NotAModel;
        var supported = bytes.Length >= 8 && bytes[..4].SequenceEqual("0MF2"u8);
        return new(supported ? ModelProbeKind.Supported : ModelProbeKind.Unsupported,
            ModelProbeConfidence.Confirmed, new ModelProbeEvidence(0, Math.Min(8, bytes.Length), "OMT formatted-stream signature and directory pointer"),
            supported ? null : "The OMT model source reader requires a complete 0MF2 header; other container revisions are unsupported.");
    }

    /// <summary>Preserves original geometry, source identities and an independent complete container census under borrowed ownership.</summary>
    /// <param name="item">The retained original container occurrence, including any outer archive identity.</param>
    /// <param name="context">The borrowed input, immutable shape/unit options and read purpose.</param>
    /// <param name="cancellationToken">Cancels bounded metadata, payload and geometry work.</param>
    /// <returns>An owned document without retaining or reopening the input.</returns>
    /// <exception cref="NotSupportedException">Selection, revision, source extent or interpretation exceeds supported bounds.</exception>
    /// <exception cref="AggregateException">Reading and retirement of owned staging resources both fail.</exception>
    /// <remarks>Seekable inputs retain their original position. Known-length sequential inputs are consumed
    /// into an owned temporary file with bounded copy buffers; the borrowed input remains open for its caller.</remarks>
    public ModelReadResult Read(ModelSourceItem item, ModelReadContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(context);
        GrannyModelSourceOptions.RejectForOtherFormat(context);
        if (item.Reference != context.Item.Reference || !ReferenceEquals(item.Source, context.Item.Source))
            throw new ArgumentException("The OMT reader must borrow the context's exact source occurrence.", nameof(item));
        cancellationToken.ThrowIfCancellationRequested();
        if (context.Input.CanSeek) return ReadCore(context, context.Input, cancellationToken);
        if (item.Length is not { } length)
            throw new NotSupportedException("Nonseekable OMT input requires a known source length for bounded file preparation.");
        if (length > int.MaxValue)
            throw new InvalidDataException("OMT offsets exceed the supported signed 32-bit range.");
        if (length < 8)
            throw new InvalidDataException($"OMT file is {length} bytes, too short to hold a header.");
        return ReadStaged(context, length, cancellationToken);
    }

    /// <summary>Adapts one sequential borrowed payload to the existing random-access parser without acquiring its source.</summary>
    /// <param name="context">Original source identities, options, cache and borrowed input.</param>
    /// <param name="length">Known decoded extent admitted by the strict OMT size limits.</param>
    /// <param name="cancellationToken">Cancels staging and parsing; cleanup always completes independently.</param>
    /// <returns>The same owned source document produced for an equivalent seekable payload.</returns>
    /// <exception cref="AggregateException">Reading and one or more owned-resource retirements fail.</exception>
    private ModelReadResult ReadStaged(ModelReadContext context, long length, CancellationToken cancellationToken)
    {
        PreparedMediaFile? prepared = null;
        FileStream? staged = null;
        ModelReadResult? result = null;
        Exception? failure = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            prepared = PreparedMediaFile.CreateAsync(context.Input, ".omt", length,
                cancellationToken: cancellationToken).GetAwaiter().GetResult();
            cancellationToken.ThrowIfCancellationRequested();
            staged = new FileStream(prepared.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.RandomAccess);
            result = ReadCore(context, staged, cancellationToken);
        }
        catch (Exception readFailure) { failure = readFailure; }
        try { staged?.Dispose(); }
        catch (Exception streamFailure)
        {
            failure = failure is null ? streamFailure : new AggregateException(failure, streamFailure);
        }
        try { prepared?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        catch (Exception fileFailure)
        {
            failure = failure is null ? fileFailure : new AggregateException(failure, fileFailure);
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }

    /// <summary>Reads original OMT semantics through a seekable cursor while retaining the original borrowed source context.</summary>
    /// <param name="context">Original occurrence, source, options, purpose and native-detail policy.</param>
    /// <param name="source">The borrowed original cursor or this read's owned staged cursor.</param>
    /// <param name="cancellationToken">Cancels bounded metadata, geometry, canvas and provenance reads.</param>
    /// <returns>A source document and census whose identities never refer to staging storage.</returns>
    private ModelReadResult ReadCore(ModelReadContext context, Stream source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var item = context.Item;
        var position = source.Position;
        ModelReadResult? result = null;
        Exception? failure = null;
        try
        {
            var input = new BorrowedBinaryReader(source, cancellationToken);
            var directory = OmtFile.ReadStrict(source, cancellationToken);
            var selected = OmtModelSelection.Select(directory, context.AppOptions);
            var units = AseModelUnits.Resolve(context);
            var shape = OmShapeFile.ParseSourceCore(input.Slice(selected.Offset, selected.Length), selected.Name, cancellationToken);
            var state = new OmtModelSourceState(context, directory, cancellationToken);
            var materialIndices = state.ReadMaterials(input, shape);
            var geometry = OmtModelGeometryBuilder.Build(shape, materialIndices, cancellationToken);
            state.NativeStates.AddRange(geometry.NativeStates, cancellationToken);
            state.Diagnostics.AddRange(geometry.Diagnostics);
            OmtModelNativeData.AddDirectory(state.NativeStates, directory, selected, item, cancellationToken);
            var hash = OmtModelNativeData.HashSource(input, state.NativeStates, context, cancellationToken);
            var document = new Slfx77.Multitool.Core.Models.ModelDocument(FormatId, selected.Name,
                [new SceneDefinition(selected.Name, [0])],
                [new SceneNode(selected.Name, Matrix4x4.Identity, meshIndex: geometry.Mesh is null ? null : 0)],
                geometry.Mesh is null ? [] : [geometry.Mesh],
                state.Materials, state.Images, [new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat)],
                sourceIdentity: $"{item.Reference}/omt-shape:{selected.Ordinal}", units: units,
                sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, SceneHandedness.LeftHanded,
                    provenance: SceneValueProvenance.ReverseEngineered,
                    evidence: "OMT source is Y-up, left-handed with clockwise-front polygons; source positions remain unchanged. See docs/formats/omt-shape.md."),
                nativeStates: state.NativeStates.Rows, diagnostics: state.Diagnostics)
            { SourceProvenance = new SceneSourceProvenance(item.Reference.Path, hash) };
            SceneValidation.ValidateStructure(document, cancellationToken);
            result = new(document, OmtModelNativeData.Coverage(directory, selected, state.UsedEntries, context, cancellationToken));
        }
        catch (Exception readFailure) { failure = readFailure; }
        try { source.Position = position; }
        catch (Exception positionFailure)
        {
            failure = failure is null ? positionFailure : new AggregateException(failure, positionFailure);
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }
}
