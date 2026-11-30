// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains Granny 1 material inputs without choosing decodable candidates or interpreting image alpha.</summary>
/// <remarks>Resolvers are borrowed for this call only. Their own allocations are outside the retained-image budget.</remarks>
internal static class GrnMaterialInspection
{
    internal const int MaximumEntries = 65_536;
    internal const long MaximumImageBytes = 512L * 1024 * 1024;
    private const int MaximumStateCharacters = 16 * 1024 * 1024;
    private const string Container = "awt.grn.texture-pixels";

    /// <summary>Copies all embedded candidates and retains external candidates without invoking a pixel decoder.</summary>
    /// <param name="sources">Joined factors and original zero-based texture slots.</param>
    /// <param name="textures">Borrowed original texture records and names.</param>
    /// <param name="resolveTexture">Borrowed encoded-candidate resolver; an empty result leaves the slot explicitly unresolved.</param>
    /// <param name="sourceIdentity">Optional exact model identity for embedded record provenance.</param>
    /// <param name="cancellationToken">Cancels between candidates, callback boundaries and material rows.</param>
    /// <returns>Inspection-only surfaces, owned encoded images and original-order slot mappings.</returns>
    /// <exception cref="NotSupportedException">A table, image count, retained-byte or metadata budget is exceeded.</exception>
    /// <exception cref="InvalidDataException">A material references an absent slot or a resolver returns a non-source image.</exception>
    /// <exception cref="OperationCanceledException">The call is canceled before publication.</exception>
    internal static GrnMaterialPreparation Prepare(IReadOnlyList<GrnMaterialSource> sources,
        IReadOnlyList<GrnTextureSource> textures, Func<string, IReadOnlyList<SceneImage>>? resolveTexture,
        string? sourceIdentity = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(textures);
        cancellationToken.ThrowIfCancellationRequested();
        if (sources.Count > MaximumEntries || textures.Count > MaximumEntries)
            throw new NotSupportedException("Granny 1 inspection exceeds its 65,536-entry table limit.");
        var images = new List<SceneImage>();
        var states = new List<SceneNativeState>();
        long imageBytes = 0;
        var stateCharacters = 0;
        for (var slot = 0; slot < textures.Count; slot++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var texture = textures[slot];
            var candidates = new JsonArray();
            for (var ordinal = 0; ordinal < texture.PixelRecords.Length; ordinal++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var record = texture.PixelRecords[ordinal];
                AdmitImage(images.Count, record.Payload.Length, ref imageBytes);
                var image = Embedded(record, slot, ordinal, sourceIdentity);
                candidates.Add(Candidate(images.Count, image.Name, "embedded", ordinal));
                images.Add(image);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var external = texture.FileName is { } fileName && resolveTexture is not null
                ? resolveTexture(fileName) : Array.Empty<SceneImage>();
            cancellationToken.ThrowIfCancellationRequested();
            if (external is null) throw new InvalidDataException("The Granny encoded candidate resolver returned null.");
            if (external.Count > MaximumEntries - images.Count)
                throw new NotSupportedException("Granny 1 inspection images exceed their 65,536-entry limit.");
            for (var ordinal = 0; ordinal < external.Count; ordinal++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var image = external[ordinal];
                if (image?.Source is not { } source)
                    throw new InvalidDataException("Granny inspection requires original source-form image candidates.");
                if (source.Derivation is not null)
                    throw new InvalidDataException("Granny inspection candidates cannot retain unrelated document derivation indices.");
                var retained = (long)(source.Original?.ByteLength ?? 0) +
                    (source.StandardPayload?.Payload.ByteLength ?? 0);
                AdmitImage(images.Count, retained, ref imageBytes);
                candidates.Add(Candidate(images.Count, image.Name, "external", ordinal));
                images.Add(image);
            }
            AddState(states, new SceneElementRef(SceneElementKind.Document), "awt.grn.texture-slot", new JsonObject
            {
                ["slot"] = slot,
                ["originalFileName"] = texture.FileName,
                ["registrationName"] = texture.RegistrationName,
                ["candidateOrder"] = "embedded-then-external",
                ["selection"] = "unresolved",
                ["missingCandidates"] = candidates.Count == 0,
                ["candidates"] = candidates
            }, ref stateCharacters);
        }
        var materials = new SceneMaterial[sources.Count];
        for (var index = 0; index < materials.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = sources[index];
            var name = sources.Count == 1 ? "granny" : string.Create(CultureInfo.InvariantCulture, $"granny_material{index + 1}");
            if (source.TextureSlot is { } slot)
            {
                if ((uint)slot >= (uint)textures.Count)
                    throw new InvalidDataException("A Granny inspection material references an absent texture slot.");
                var requirement = new SceneMaterialPreparationRequirement("awt.grn.material-preparation",
                    "Texture candidate selection and pixel-dependent alpha behavior require Granny material preparation. " +
                    "Inspection retains original candidates without selecting a successful decoder result.");
                materials[index] = SceneMaterial.FromSource(name,
                    new SceneMaterialSource(source.BaseColor, true, SceneLightingModel.Lambert,
                        requiredPreparation: requirement), new SceneRenderState(cull: SceneCullMode.None));
            }
            else
                materials[index] = new SceneMaterial(name, source.BaseColor, doubleSided: true, unlit: true);
            AddState(states, new SceneElementRef(SceneElementKind.Material, index), "awt.grn.material-input", new JsonObject
            {
                ["materialOrdinal"] = index,
                ["textureSlot"] = source.TextureSlot,
                ["baseColor"] = new JsonArray(source.BaseColor.X, source.BaseColor.Y, source.BaseColor.Z, source.BaseColor.W),
                ["textureSelection"] = source.TextureSlot.HasValue ? "unresolved" : "untextured"
            }, ref stateCharacters);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return GrnMaterialPreparation.FromInspection(materials, [.. images], [.. states]);
    }

    /// <summary>Checks inclusive aggregate image limits before copying another embedded record or retaining an external image.</summary>
    /// <param name="count">Existing image occurrences, including repeated immutable candidates.</param>
    /// <param name="bytes">Bytes retained by the next occurrence.</param>
    /// <param name="retained">Current aggregate, updated only for admitted content.</param>
    /// <exception cref="NotSupportedException">The next occurrence exceeds the declared image count or bytes.</exception>
    private static void AdmitImage(int count, long bytes, ref long retained)
    {
        if (count >= MaximumEntries || bytes > MaximumImageBytes - retained)
            throw new NotSupportedException("Granny 1 inspection images exceed 65,536 entries or 512 MiB.");
        retained += bytes;
    }

    /// <summary>Copies the complete original pixel record, preserving invalid headers without inventing dimensions.</summary>
    /// <param name="record">Original 0303 header and body, borrowed for this copy.</param>
    /// <param name="slot">Original texture slot.</param><param name="ordinal">Original embedded candidate ordinal.</param>
    /// <param name="sourceIdentity">Optional exact model identity.</param>
    /// <returns>An owned source image; neither PNG nor decoded pixels are produced.</returns>
    private static SceneImage Embedded(GrannyRecord record, int slot, int ordinal, string? sourceIdentity)
    {
        var data = record.Payload.Span;
        var hasHeader = data.Length >= 12;
        uint? width = hasHeader ? LittleEndian.U32(data, 0) : null;
        uint? height = hasHeader ? LittleEndian.U32(data, 4) : null;
        uint? format = hasHeader ? LittleEndian.U32(data, 8) : null;
        var descriptor = new SceneTextureDescriptor(
            width: width is > 0 and <= int.MaxValue ? (int)width.Value : null,
            height: height is > 0 and <= int.MaxValue ? (int)height.Value : null,
            pixelFormatNamespace: format.HasValue ? Container : null,
            pixelFormatCode: format?.ToString(CultureInfo.InvariantCulture),
            bitsPerPixel: format == 0 ? 32 : null,
            channels: format switch { 0 or 5 => SceneTextureChannels.Rgba, 4 => SceneTextureChannels.Rgb, _ => SceneTextureChannels.Unknown },
            compression: format switch { 0 => "none", 4 => "BIKi", 5 => "BIKi-alpha", _ => null },
            layout: "original-12-byte-header-and-body");
        var name = string.Create(CultureInfo.InvariantCulture, $"texture{slot + 1}.embedded{ordinal}");
        var location = sourceIdentity is null ? null : new SceneSourceLocation(sourceIdentity,
            string.Create(CultureInfo.InvariantCulture, $"texture-slot:{slot}/pixel-record:{ordinal}"));
        var metadata = new JsonObject
        {
            ["textureSlot"] = slot,
            ["embeddedOrdinal"] = ordinal,
            ["tag"] = record.Tag,
            ["descendantCount"] = record.DescendantCount,
            ["hasCompleteHeader"] = hasHeader,
            ["declaredWidth"] = width,
            ["declaredHeight"] = height,
            ["declaredFormat"] = format,
            ["headerRecognizedEncoding"] = format is 0 or 4 or 5
        };
        return new SceneImage(name, new SceneImageSource(Container, descriptor,
            new SceneImagePayload(Container, data), location, origin: SceneImageOrigin.SourceReference), metadata.ToJsonString());
    }

    /// <summary>Records one image occurrence without treating its label or descriptor as successful decoder admission.</summary>
    private static JsonObject Candidate(int imageIndex, string name, string origin, int ordinal) => new()
    {
        ["imageIndex"] = imageIndex,
        ["name"] = name,
        ["origin"] = origin,
        ["ordinal"] = ordinal
    };

    /// <summary>Retains bounded native mappings independently of source buffers and candidate resolvers.</summary>
    /// <param name="states">Destination state list.</param><param name="target">Typed document target.</param>
    /// <param name="kind">Invariant mapping schema identity.</param><param name="payload">Owned original-order mapping.</param>
    /// <param name="characters">Aggregate retained JSON character count.</param>
    /// <exception cref="NotSupportedException">The aggregate native mapping text exceeds 16 MiB.</exception>
    private static void AddState(List<SceneNativeState> states, SceneElementRef target, string kind,
        JsonObject payload, ref int characters)
    {
        var json = payload.ToJsonString();
        if (json.Length > SceneNativeState.MaximumPayloadCharacters || json.Length > MaximumStateCharacters - characters)
            throw new NotSupportedException("Granny 1 inspection mappings exceed a 1 MiB row or 16 MiB aggregate text budget.");
        characters += json.Length;
        states.Add(new SceneNativeState(target, kind, 1, json));
    }
}
