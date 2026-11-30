// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Bounds original Granny reads and records independent source coverage around existing appearance producers.</summary>
internal static class GrannyModelSourceRead
{
    internal const int MaximumExpandedBytes = 512 * 1024 * 1024;
    private const int MaximumFullBytes = 128 * 1024 * 1024;

    /// <summary>Checks borrowed identity and unit options before either Granny generation reads its input.</summary>
    /// <param name="item">The exact original source occurrence.</param>
    /// <param name="context">The borrowed input and requested read purpose.</param>
    /// <param name="token">Cancels before any input or companion work.</param>
    /// <returns>The caller's explicit or unknown physical source units.</returns>
    /// <exception cref="NotSupportedException">Conversion has no verified or explicitly supplied physical source units.</exception>
    internal static SceneUnits Validate(ModelSourceItem item, ModelReadContext context, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(context);
        token.ThrowIfCancellationRequested();
        if (item.Reference != context.Item.Reference || !ReferenceEquals(item.Source, context.Item.Source))
            throw new ArgumentException("The Granny reader must borrow the context's exact source occurrence.", nameof(item));
        if (context.AppOptions.ContainsKey(OmtModelSelection.OptionName))
            throw new ArgumentException("omt-shape-ordinal applies only to OMT inputs.", nameof(context));
        return AseModelUnits.Resolve(context);
    }

    /// <summary>Reads one original payload within the encoded budget, leaving the caller's stream open.</summary>
    internal static byte[] ReadBytes(Stream input, CancellationToken token, Gr2SourceFootprint? footprint = null)
    {
        token.ThrowIfCancellationRequested();
        var maximum = footprint?.EncodedBytes ?? GrannyModelLoader.MaximumSourceBytes;
        if (footprint is not null && input.CanSeek && input.Length - input.Position != maximum)
            throw new IOException("The Granny encoded extent changed after memory admission.");
        if (input.CanSeek && input.Length - input.Position > maximum)
            throw new NotSupportedException("Granny encoded input exceeds 512 MiB.");
        var bytes = AseModelSourceReader.ReadBytes(input, maximum, token);
        footprint?.ValidateBytes(bytes, token);
        return bytes;
    }

    /// <summary>Reads an explicit animation once and closes only its borrowed source's newly opened stream.</summary>
    internal static byte[] ReadCompanion(ModelSourceItem item, CancellationToken token, Gr2SourceFootprint? footprint = null,
        AseModelReadCache? cache = null)
    {
        footprint?.ValidateIdentity(item);
        if (cache is not null)
        {
            var retained = item.OpenReadAsync(token).AsTask().GetAwaiter().GetResult();
            cache.RetainPreflightInput(retained);
            return ReadBytes(retained, token, footprint);
        }
        using var input = item.OpenReadAsync(token).AsTask().GetAwaiter().GetResult();
        return ReadBytes(input, token, footprint);
    }

    /// <summary>Inventories original Granny 1 tag tables before the appearance builder can choose successful meshes.</summary>
    /// <remarks>Counts, terminators, extents and descendants are checked before the legacy parser allocates table arrays.</remarks>
    internal static List<ModelSourceElement> CensusGrn(byte[] bytes, CancellationToken token)
    {
        if (!GrannyFile.IsGranny(bytes)) throw new InvalidDataException("Not a complete Granny 1 header.");
        var elements = new List<ModelSourceElement> { new("file-layout", "encoded-file-layout") };
        var sections = UInt32(bytes, 0x44);
        if (sections > (bytes.Length - 0x60) / 20 || sections >= ModelSourceCoverage.MaximumElements)
            throw new InvalidDataException("Granny 1 section count exceeds the source extent or census budget.");
        for (var section = 0; section < sections; section++)
        {
            token.ThrowIfCancellationRequested();
            var baseValue = UInt32(bytes, 0x60 + section * 20 + 8);
            if (baseValue > bytes.Length - 16) throw new InvalidDataException("Granny 1 section header is outside the input.");
            var start = (int)baseValue;
            var count = UInt32(bytes, start);
            if (count == 0 || count > (bytes.Length - start - 16) / 12 ||
                count > ModelSourceCoverage.MaximumElements - elements.Count)
                throw new InvalidDataException("Granny 1 record count exceeds its table or census budget.");
            elements.Add(new($"section:{section}", $"section:{UInt32(bytes, 0x60 + section * 20):x8}"));
            var previous = 16L + count * 12;
            for (var record = 0; record < count; record++)
            {
                token.ThrowIfCancellationRequested();
                var tableOffset = start + 16 + record * 12;
                var tag = UInt32(bytes, tableOffset);
                var offset = UInt32(bytes, tableOffset + 4);
                var descendants = UInt32(bytes, tableOffset + 8);
                if (offset < previous || offset > bytes.Length - start || descendants > count - record - 1)
                    throw new InvalidDataException("Granny 1 record spans or descendants exceed the declared table.");
                previous = offset;
                if (record == count - 1)
                {
                    if (tag != GrannyFile.Terminator) throw new InvalidDataException("Granny 1 table has no final terminator.");
                }
                else elements.Add(new($"section:{section}/record:{record}", $"tag:{tag:x8}"));
            }
        }
        return elements;
    }

    /// <summary>Checks the full declared section expansion before entering existing synchronous compression codecs.</summary>
    internal static Gr2TypeTree ParseGr2(byte[] bytes, string name, CancellationToken token,
        int maximumExpandedBytes = MaximumExpandedBytes, Gr2AnimationReadBudget? animationBudget = null)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.Length >= 0x34 && UInt32(bytes, 0x30) > ModelSourceCoverage.MaximumElements - 2)
            throw new NotSupportedException("Granny 2 declared section count exceeds the source census budget.");
        var source = Gr2Container.Parse(bytes, name);
        if (source.Sections.Count > ModelSourceCoverage.MaximumElements - 2)
            throw new NotSupportedException("Granny 2 section count exceeds the source census budget.");
        long expanded = 0;
        foreach (var section in source.Sections)
        {
            token.ThrowIfCancellationRequested();
            expanded += section.ExpandedDataSize;
            if (expanded > maximumExpandedBytes)
                throw new NotSupportedException(maximumExpandedBytes == MaximumExpandedBytes
                    ? "Granny 2 expanded sections exceed 512 MiB."
                    : "Granny 2 expanded sections exceed the admitted working budget.");
        }
        var tree = Gr2TypeTree.Parse(source, animationBudget);
        token.ThrowIfCancellationRequested();
        return tree;
    }

    /// <summary>Records every independently declared container section, regardless of the model objects it contains.</summary>
    internal static List<ModelSourceElement> CensusGr2(Gr2TypeTree tree, CancellationToken token)
    {
        var elements = new List<ModelSourceElement> { new("file-layout", "encoded-file-layout"), new("container", "container-header") };
        foreach (var section in tree.File.Container.Sections)
        {
            token.ThrowIfCancellationRequested();
            elements.Add(new($"section:{section.Index}", $"section-compression:{(uint)section.Compression}"));
        }
        return elements;
    }

    /// <summary>Adds original source identity, bounded complete-file detail and explicit derived-appearance limits.</summary>
    internal static ModelReadResult Complete(string format, ModelDocument original, byte[] bytes,
        IReadOnlyList<ModelSourceElement> census, ModelReadContext context, SceneUnits units,
        GrannyModelSourceTextures textures, ModelSourceItem? animation, byte[]? animationBytes,
        IEnumerable<SceneNativeState>? animationStates, CancellationToken token,
        Gr2SourceAnimationSelection? animationSelection = null)
    {
        token.ThrowIfCancellationRequested();
        var native = original.NativeStates.ToList();
        if (animationSelection is not null) native.Add(animationSelection.NativeState);
        if (animationStates is not null) native.AddRange(animationStates);
        native.AddRange(textures.NativeStates);
        native.Add(Provenance(context.Item, bytes, "model"));
        if (animation is not null) native.Add(Provenance(animation, animationBytes!, "animation"));
        if (context.NativeDetail == ModelNativeDetail.Full)
        {
            if ((long)bytes.Length + (animationBytes?.Length ?? 0) > MaximumFullBytes)
                throw new NotSupportedException("Granny full encoded source detail exceeds its aggregate 128 MiB budget.");
            AddRaw(native, context.Item, bytes, "model", token);
            if (animation is not null) AddRaw(native, animation, animationBytes!, "animation", token);
        }
        var diagnostics = original.Diagnostics.Concat(textures.Diagnostics).Append(new SceneDiagnostic(
            "awt.granny.source-interpretation", DocumentText.Raw(
                (format == "awt.gr2"
                    ? "Typed Granny 2 geometry retains declared raw four-byte skin weights and source normals under its qualified source policy; ordinary vertex data uses existing preparation. Source basis is represented by the existing Y-up parent transform. "
                    : "Typed geometry is the existing derived appearance: skin weights are normalized, missing normals are repaired, source basis is represented by the existing Y-up parent transform. ") +
                (context.Purpose == ModelReadPurpose.Inspection
                    ? "Encoded texture candidates are retained without decoding pixels; source materials explicitly retain unresolved texture selection and alpha preparation. "
                    : "Textures use existing decoding, alpha and UV-wrap rules. ") +
                "Original record/section payloads are retained independently; this is not exact typed interpretation of every source field. " +
                "Only explicitly selected animation is applied. Unknown native declarations are not claims of rendering support. " +
                (context.NativeDetail == ModelNativeDetail.Full ? "Complete original file bytes are retained in ordered chunks." :
                    "Unparsed file-prefix, table-layout and padding bytes are omitted at metadata detail; select full detail to retain the original file."))));
        if (animationSelection?.Diagnostic is { } animationDiagnostic) diagnostics = diagnostics.Append(animationDiagnostic);
        var document = new ModelDocument(format, original.Name, original.Scenes, original.Nodes, original.Meshes,
            original.Materials, original.Images, original.Samplers, original.Animations, original.DefaultSceneIndex,
            context.Item.Reference.ToString(), original.ExtrasJson, original.Skins, diagnostics, units, original.SourceBasis,
            native, original.LayerSets, original.Palettes, original.Cameras)
        { SourceProvenance = new SceneSourceProvenance(context.Item.Reference.Path, Convert.ToHexStringLower(SHA256.HashData(bytes))) };
        SceneValidation.ValidateStructure(document, token);
        var coverage = new ModelSourceCoverage(context.Item.Reference,
            "Complete original Granny section/tag-table inventory, independent of successful model and material preparation. " +
            "NativeOnly describes exact retained source records or section packets; typed appearance remains derived. File layout has its own disposition." +
            (animationSelection is null ? string.Empty : " " + animationSelection.Evidence),
            census, census.Select(element => animationSelection?.Classify(element.Identity) ?? new ModelSourceClassification(element.Identity,
                element.Identity == "file-layout" && context.NativeDetail != ModelNativeDetail.Full
                    ? ModelSourceCoverageKind.Dropped : ModelSourceCoverageKind.NativeOnly,
                element.Identity == "file-layout" ? "Complete encoded layout is retained only at full detail." :
                    "Original parsed source payload retained separately from derived typed appearance.")), token);
        return new ModelReadResult(document, coverage);
    }

    /// <summary>Records the exact model or animation occurrence and original same-read digest.</summary>
    private static SceneNativeState Provenance(ModelSourceItem item, byte[] bytes, string role) => new(
        new(SceneElementKind.Document), "awt.granny.source", 1,
        new JsonObject
        {
            ["role"] = role,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            ["sourceId"] = item.Reference.SourceId,
            ["path"] = item.Reference.Path,
            ["occurrence"] = item.Reference.OccurrenceId
        }.ToJsonString(),
        new SceneSourceLocation(item.Reference.ToString(), assetReference: item.Reference));

    /// <summary>Copies full source bytes in cancellable bounded rows, retaining their original offsets and role.</summary>
    private static void AddRaw(List<SceneNativeState> states, ModelSourceItem item, byte[] bytes, string role, CancellationToken token)
    {
        const int chunkSize = 1024 * 1024;
        for (var offset = 0; offset < bytes.Length; offset += chunkSize)
        {
            token.ThrowIfCancellationRequested();
            var length = Math.Min(chunkSize, bytes.Length - offset);
            states.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.granny.raw", 1,
                new JsonObject { ["role"] = role, ["offset"] = offset, ["length"] = length }.ToJsonString(),
                new SceneSourceLocation(item.Reference.ToString(), byteOffset: offset, byteLength: length, assetReference: item.Reference),
                bytes.AsMemory(offset, length)));
        }
    }

    /// <summary>Reads one already-bounded original little-endian table word.</summary>
    private static uint UInt32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
}
