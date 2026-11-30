// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains original Granny 2 texture constituents and address mappings without choosing decodable appearance.</summary>
/// <param name="resolveTexture">Borrowed external encoded-image resolver.</param>
/// <param name="sourceIdentity">Exact model identity for embedded image provenance.</param>
/// <param name="cancellationToken">Preparation lifetime.</param>
/// <remarks>This collector is transient. Prepared output receives only immutable images, surfaces and native rows.
/// Image metadata and native mappings each have a 16,777,216-character aggregate retained-text budget. The embedded reader
/// preflights payload bytes before copying; a returned per-texture metadata batch may temporarily add up to
/// its own 16,777,216-character limit before admission here. External resolver allocations remain the resolver's responsibility.</remarks>
internal sealed class Gr2MaterialInspection(Func<string, IReadOnlyList<SceneImage>>? resolveTexture,
    string? sourceIdentity, CancellationToken cancellationToken)
{
    private const int MaximumEntries = 65_536;
    private const long MaximumImageBytes = 512L * 1024 * 1024;
    private const int MaximumStateCharacters = 16 * 1024 * 1024;
    private readonly Dictionary<Gr2Address, int> _textureGroups = [];
    private readonly List<(JsonObject Input, int ReservedCharacters)> _materialInputs = [];
    private long _imageBytes;
    private int _stateCharacters;
    private int _imageMetadataCharacters;
    private int _pendingMaterialCharacters;

    /// <summary>Gets owned source images in grouped external-then-embedded order.</summary>
    internal List<SceneImage> Images { get; } = [];
    /// <summary>Gets inspection surfaces in global prepared material order.</summary>
    internal List<SceneMaterial> Materials { get; } = [];
    /// <summary>Gets original-address maps and exact image constituent indices.</summary>
    internal List<SceneNativeState> NativeStates { get; } = [];

    /// <summary>Records one distinct original material while reusing textures strictly by their reflected address.</summary>
    /// <param name="index">The global prepared material index.</param><param name="address">Original material address.</param>
    /// <param name="name">Existing presentation label.</param><param name="texture">Existing diffuse-map interpretation, if any.</param>
    /// <param name="source">Original material for ordered property retention; omitted by address-only callers.</param>
    /// <param name="selection">Exact lookup result, when prepared by the shared builder path.</param>
    /// <exception cref="InvalidDataException">Indices disagree or the encoded resolver returns invalid source images.</exception>
    /// <exception cref="NotSupportedException">An image, material or mapping budget is exceeded.</exception>
    internal void AddMaterial(int index, Gr2Address address, string name, Gr2Object? texture, Gr2Object? source = null,
        Gr2MaterialTextureSelection? selection = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (index != Materials.Count) throw new InvalidDataException("Granny 2 inspection material indices diverged.");
        if (Materials.Count >= MaximumEntries)
            throw new NotSupportedException("Granny 2 inspection exceeds 65,536 materials.");
        var graph = source is null ? null : Gr2MaterialGraph.Read(source, cancellationToken);
        int? group = texture is null ? null : TextureGroup(texture);
        var input = new JsonObject
        {
            ["materialOrdinal"] = index,
            ["materialAddress"] = Address(address),
            ["name"] = name,
            ["diffuseTextureAddress"] = texture is null ? null : Address(texture.Address),
            ["textureGroupOrdinal"] = group,
            ["textureSelection"] = texture is null ? "untextured" : "unresolved",
            ["interpretation"] = selection is { PolicyId: Gr2MaterialTextureSelection.LcpType2Policy }
                ? selection.PolicyId : "existing-direct-or-first-diffuse-map"
        };
        if (selection is not null)
            input["sourceTextureLookup"] = Gr2MaterialTextureMetadata.Create(index, address, selection, cancellationToken);
        if (graph is not null) input["sourceGraph"] = graph;
        // Reserve the final wrap property before retaining pending material graphs between AddMaterial and CompleteWrap.
        var reserved = checked(input.ToJsonString().Length + 64);
        if (reserved > SceneNativeState.MaximumPayloadCharacters ||
            reserved > MaximumStateCharacters - _stateCharacters - _pendingMaterialCharacters)
            throw new NotSupportedException("Granny 2 pending material mappings exceed their retained-text budget.");
        _pendingMaterialCharacters += reserved;
        _materialInputs.Add((input, reserved));
        Materials.Add(texture is null
            ? new SceneMaterial(name, Vector4.One, doubleSided: true, unlit: true)
            : UnresolvedMaterial(name, "Texture candidate selection, embedded constituent decoding and pixel-dependent alpha behavior require " +
                "Granny material preparation. Inspection does not select a successful decoder result."));
    }

    /// <summary>Retains a textured source's unresolved interpretation without asserting that its white summary is prepared appearance.</summary>
    /// <param name="name">The original material label.</param>
    /// <param name="reason">The inspection or failed conversion preparation reason, including available original slot identities.</param>
    /// <returns>An immutable material requiring actual texture and alpha preparation before rendered output.</returns>
    internal static SceneMaterial UnresolvedMaterial(string name, string reason) =>
        SceneMaterial.FromSource(name, new SceneMaterialSource(Vector4.One, true, SceneLightingModel.Lambert,
            requiredPreparation: new SceneMaterialPreparationRequirement("awt.gr2.material-preparation", reason)),
            new SceneRenderState(cull: SceneCullMode.None));

    /// <summary>Publishes material mappings after the shared geometry pass computes its existing UV-wrap policy.</summary>
    /// <param name="materials">Prepared material placeholders with final wrap decisions in matching order.</param>
    /// <exception cref="InvalidDataException">The shared material count no longer matches the inspection indices.</exception>
    internal void CompleteWrap(IReadOnlyList<RenderMaterial> materials)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (materials.Count != Materials.Count)
            throw new InvalidDataException("Granny 2 inspection material count diverged.");
        for (var index = 0; index < materials.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (input, reserved) = _materialInputs[index];
            input["derivedRepeatTexture"] = materials[index].RepeatTexture;
            AddState(new SceneElementRef(SceneElementKind.Material, index), "awt.gr2.material-input", input, reserved);
        }
    }

    /// <summary>Retains external candidates before all embedded image/mip constituents without selecting either branch.</summary>
    /// <param name="texture">Borrowed original texture, deduplicated by exact section and offset.</param>
    /// <returns>The stable original texture-group ordinal.</returns>
    private int TextureGroup(Gr2Object texture)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_textureGroups.TryGetValue(texture.Address, out var found)) return found;
        if (_textureGroups.Count >= MaximumEntries)
            throw new NotSupportedException("Granny 2 inspection exceeds 65,536 texture groups.");
        var group = _textureGroups.Count;
        var sourceName = Gr2TextureInspection.ReadFileName(texture);
        var external = !string.IsNullOrWhiteSpace(sourceName) && resolveTexture is not null
            ? resolveTexture(sourceName) : Array.Empty<SceneImage>();
        cancellationToken.ThrowIfCancellationRequested();
        if (external is null) throw new InvalidDataException("The Granny encoded candidate resolver returned null.");
        var externalRows = Retain(external);
        var embedded = Gr2TextureInspection.Read(texture, string.Create(CultureInfo.InvariantCulture, $"texture{group}"), sourceIdentity,
            MaximumImageBytes - _imageBytes, cancellationToken);
        var embeddedRows = Retain(embedded);
        AddState(new SceneElementRef(SceneElementKind.Document), "awt.gr2.texture-group", new JsonObject
        {
            ["textureGroupOrdinal"] = group,
            ["textureAddress"] = Address(texture.Address),
            ["originalFileName"] = sourceName,
            ["resolutionOrder"] = "external-then-embedded",
            ["selection"] = "unresolved",
            ["externalCandidates"] = externalRows,
            ["embeddedConstituents"] = embeddedRows
        });
        _textureGroups.Add(texture.Address, group);
        return group;
    }

    /// <summary>Admits source images with bounded aggregate ownership and records their global and branch-local indices.</summary>
    /// <param name="images">Encoded candidates or grouped embedded constituents.</param>
    /// <returns>Mapping rows; names never act as identity.</returns>
    private JsonArray Retain(IReadOnlyList<SceneImage> images)
    {
        if (images.Count > MaximumEntries - Images.Count)
            throw new NotSupportedException("Granny 2 inspection exceeds 65,536 image constituents.");
        var rows = new JsonArray();
        for (var ordinal = 0; ordinal < images.Count; ordinal++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = images[ordinal];
            if (image?.Source is not { } source || source.Derivation is not null)
                throw new InvalidDataException("Granny inspection requires original source-form images without derivation indices.");
            var bytes = (long)(source.Original?.ByteLength ?? 0) + (source.StandardPayload?.Payload.ByteLength ?? 0);
            if (bytes > MaximumImageBytes - _imageBytes)
                throw new NotSupportedException("Granny 2 inspection images exceed 512 MiB.");
            var metadataCharacters = image.ExtrasJson?.Length ?? 0;
            if (metadataCharacters > MaximumStateCharacters - _imageMetadataCharacters)
                throw new NotSupportedException("Granny 2 inspection image metadata exceeds 16,777,216 characters.");
            _imageBytes += bytes;
            _imageMetadataCharacters += metadataCharacters;
            rows.Add(new JsonObject { ["imageIndex"] = Images.Count, ["ordinal"] = ordinal, ["name"] = image.Name });
            Images.Add(image);
        }
        return rows;
    }

    /// <summary>Copies one exact reflected identity into portable native mapping metadata.</summary>
    private static JsonObject Address(Gr2Address address) => new() { ["section"] = address.Section, ["offset"] = address.Offset };

    /// <summary>Publishes bounded JSON rows without retaining borrowed objects or callbacks.</summary>
    /// <param name="target">Portable mapping target.</param><param name="kind">Invariant mapping identity.</param>
    /// <param name="payload">Owned exact original-order metadata.</param>
    /// <param name="reservedCharacters">Pending material allowance replaced by this final serialized row.</param>
    private void AddState(SceneElementRef target, string kind, JsonObject payload, int reservedCharacters = 0)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var json = payload.ToJsonString();
        if (json.Length > SceneNativeState.MaximumPayloadCharacters ||
            json.Length > MaximumStateCharacters - _stateCharacters - _pendingMaterialCharacters + reservedCharacters)
            throw new NotSupportedException("Granny 2 inspection mappings exceed 1,048,576 characters per row or 16,777,216 characters total.");
        _stateCharacters += json.Length;
        _pendingMaterialCharacters -= reservedCharacters;
        NativeStates.Add(new SceneNativeState(target, kind, 1, json));
    }
}
