using System.Globalization;
using System.Text.Json;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Projects prepared model facts into shared native details without reading files or owning navigation.</summary>
internal static class ModelDetailsPresentation
{
    /// <summary>Snapshots the selected options, actual preparation metadata and verified registration evidence.</summary>
    /// <param name="domain">The caller's exact source, generation and occurrence mapping.</param>
    /// <param name="request">The selected source and captured workflow options.</param>
    /// <param name="result">The already prepared model or retained direct GLB.</param>
    /// <param name="engineClass">An existing engine class association, or null when unknown.</param>
    /// <param name="character">Optional verified character registration supplied by the application adapter.</param>
    /// <param name="nativeUnsupportedReason">An additional native GLB renderer limitation when import itself succeeded.</param>
    /// <param name="target">Optional exact model occurrence retained by the caller across recipe changes.</param>
    /// <returns>Immutable, live-localizable details borrowing only the supplied inspection identity.</returns>
    /// <exception cref="ArgumentException">The target belongs to another domain.</exception>
    internal static StructuredDocument Create(InspectionDomain domain, ModelPreviewRequest request,
        ModelPreviewPreparation result, string? engineClass = null, GamAnimationBinding? character = null,
        string? nativeUnsupportedReason = null, InspectionTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(result);
        var verified = character?.Registration.Verified == true ? character : null;
        var associatedClass = verified?.Class ?? engineClass;
        var facts = new List<DocumentProperty>();
        switch (request.Source)
        {
            case ModelSource.Shape:
                facts.Add(Fact("Container", DocumentText.Raw(Path.GetFileName(request.Path))));
                facts.Add(Fact("Chunk", Count(request.ChunkId)));
                break;
            case ModelSource.Ase:
                facts.Add(Fact("File", DocumentText.Raw(Path.GetFileName(request.Path))));
                facts.Add(Fact("EngineClass", string.IsNullOrWhiteSpace(associatedClass)
                    ? Text("NoneKnown") : DocumentText.Raw(associatedClass)));
                break;
            case ModelSource.Granny1:
            case ModelSource.Granny2:
                facts.Add(Fact("File", DocumentText.Raw(Path.GetFileName(request.Path))));
                facts.Add(Fact("Format", Text(request.Source == ModelSource.Granny1 ? "FormatGranny1" : "FormatGranny2")));
                facts.Add(Fact("Animation", Animation(request, result)));
                break;
            case ModelSource.Glb:
                facts.Add(Fact("File", DocumentText.Raw(Path.GetFileName(request.Path))));
                facts.Add(Fact("Format", Text("FormatGlb")));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), "The model source has no detail presentation.");
        }
        facts.Add(Fact("Triangles", DocumentText.Raw(result.Triangles.ToString("N0", CultureInfo.InvariantCulture))));
        if (result.Document is { } document)
        {
            facts.Add(Fact("Textures", Count(document.Textures.Count)));
            if (request.Source is ModelSource.Granny1 or ModelSource.Granny2)
            {
                facts.Add(Fact("Bones", Count(document.Skins.Sum(static skin => skin.JointNodeIndices.Length))));
                facts.Add(Fact("Clips", Count(document.SkeletalAnimations.Count)));
            }
        }
        else if (result.SharedScene is { } imported)
        {
            facts.Add(Fact("Textures", Count(imported.Images.Count)));
            facts.Add(Fact("Clips", Count(imported.Animations.Count)));
            facts.Add(Fact("Bones", Count(imported.Skins.Sum(static skin => skin.JointNodeIndices.Count))));
        }
        if (result.Frames > 1) facts.Add(Fact("Frames", Count(result.Frames)));

        var properties = new List<DocumentProperty> { Fact("SourcePath", DocumentText.Raw(request.Path)) };
        if (!string.IsNullOrWhiteSpace(associatedClass)) properties.Add(Fact("EngineClass", DocumentText.Raw(associatedClass)));
        if (verified is not null)
        {
            properties.Add(Fact("NativeId", DocumentText.Raw(verified.Code)));
            properties.Add(Fact("IdleTag", DocumentText.Raw(verified.Registration.Tag)));
            properties.Add(Fact("IdleFile", DocumentText.Raw(verified.Registration.File)));
            properties.Add(Fact("RegistrationSite", DocumentText.Raw(verified.Registration.Site)));
            properties.Add(Fact("RegistrationFunction", DocumentText.Raw(verified.Registration.Function)));
            properties.Add(Fact("Executable", DocumentText.Raw(verified.Executable)));
            properties.Add(Fact("ExecutablePath", DocumentText.Raw(verified.ExecutablePath)));
            properties.Add(Fact("ExecutableSha256", DocumentText.Raw(verified.ExecutableSha256)));
        }
        var title = verified is null ? DocumentText.Raw(request.DisplayName) : CharacterLabel.Select(nativeId: verified.Code);
        return new StructuredDocument(domain, title, target: target, facts: facts, properties: properties,
            note: Note(request, result, associatedClass, nativeUnsupportedReason));
    }

    /// <summary>Reports the prepared scene's actual clip/source before considering captured legacy own/bind choices.</summary>
    /// <param name="request">The selected options, independent of combo-box positions.</param>
    /// <param name="result">The result whose animation source is authoritative when available.</param>
    /// <returns>A raw prepared filename or clip name, or a localized own-file/bind-pose value.</returns>
    private static DocumentText Animation(ModelPreviewRequest request, ModelPreviewPreparation result)
    {
        if (result.SharedScene is { } scene)
        {
            if (scene.Animations.Count == 0)
            {
                return Text("BindPose");
            }
            var label = AnimationLabel(scene, 0);
            if (!string.IsNullOrWhiteSpace(label))
            {
                return DocumentText.Raw(label);
            }
        }
        var clip = result.Document?.AnimationSourceIdentity ?? request.AnimationPath;
        if (clip is not null)
        {
            return DocumentText.Raw(FileLabel(clip));
        }
        return Text(request.Source is ModelSource.Granny1 or ModelSource.Granny2 && request.AnimateOwnAnimation
            ? "OwnAnimation" : "BindPose");
    }

    /// <summary>Labels an actual clip from its retained external source, or its authored basename when no unique source is known.</summary>
    /// <param name="scene">The immutable prepared scene and its original source metadata.</param>
    /// <param name="clipIndex">The exact composed animation index, independent of duplicate display names.</param>
    /// <returns>A display-only filename; no animation, source or export metadata is changed.</returns>
    /// <exception cref="ArgumentNullException">The scene is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The clip index is absent.</exception>
    /// <remarks>Visits one composition-v2 placement list and its source-native rows; parsing uses O(retained metadata length) scratch space.
    /// ModelDocument construction validates the outer extras as a JSON object. Invalid composition declarations or nested
    /// source JSON fall back to the authored clip basename; ambiguous ownership and nested composition are not inferred.</remarks>
    internal static string AnimationLabel(ModelDocument scene, int clipIndex)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if ((uint)clipIndex >= (uint)scene.Animations.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(clipIndex));
        }
        var fallback = FileLabel(scene.Animations[clipIndex].Name);
        if (scene.ExtrasJson is not { } extras)
        {
            return fallback;
        }
        using var metadata = JsonDocument.Parse(extras);
        return AnimationSourceLabel(metadata.RootElement, scene.NativeStates, 0, scene.NativeStates.Count, scene.SourceFormat) ??
            ComposedAnimationSourceLabel(metadata.RootElement, clipIndex, scene) ?? fallback;
    }

    /// <summary>Reads only the adapter's actual external animation identity from an object-shaped source declaration.</summary>
    /// <param name="metadata">The original source extras.</param>
    /// <param name="states">Retained source provenance, scoped to the exact composition owner when applicable.</param>
    /// <param name="offset">The first native row owned by that source.</param>
    /// <param name="count">The already validated number of rows in that source's range.</param>
    /// <param name="sourceFormat">The declared source producer; registered source readers require typed occurrence provenance.</param>
    /// <returns>The admitted asset filename, a legacy physical-source filename, or null for unresolvable provenance.</returns>
    private static string? AnimationSourceLabel(JsonElement metadata, IReadOnlyList<SceneNativeState> states,
        int offset, int count, string? sourceFormat)
    {
        if (metadata.ValueKind != JsonValueKind.Object ||
            !metadata.TryGetProperty("aweAnimationSource", out var source) ||
            source.ValueKind != JsonValueKind.String || source.GetString() is not { } identity)
        {
            return null;
        }
        var hasSourceProvenance = sourceFormat is "awt.grn" or "awt.gr2";
        for (var index = offset; index < offset + count; index++)
        {
            var state = states[index];
            hasSourceProvenance |= state.Kind == "awt.granny.source";
            if (AnimationSourceReference(state, identity) is not { } reference)
            {
                continue;
            }
            // Once admitted, keep the first occurrence fixed and reject any distinct matching occurrence afterward.
            for (var remaining = index + 1; remaining < offset + count; remaining++)
            {
                if (AnimationSourceReference(states[remaining], identity) is { } other && other != reference)
                {
                    return null;
                }
            }
            var admittedLabel = FileLabel(reference.Path);
            return string.IsNullOrWhiteSpace(admittedLabel) ? null : admittedLabel;
        }
        // Source-reader identities are opaque record text. Only their retained typed occurrence supplies a path.
        if (hasSourceProvenance)
        {
            return null;
        }
        // Physical appearance builders predate that provenance and already supply an actual source path here.
        var label = FileLabel(identity);
        return string.IsNullOrWhiteSpace(label) ? null : label;
    }

    /// <summary>Admits one original animation occurrence by exact retained identity and the known source schema.</summary>
    /// <param name="state">One immutable source-native row within the already validated owner range.</param>
    /// <param name="identity">The exact opaque animation identity retained by the appearance producer.</param>
    /// <returns>The admitted typed occurrence, or null for another role, identity or unsupported provenance.</returns>
    private static AssetReference? AnimationSourceReference(SceneNativeState state, string identity)
    {
        if (state.Kind != "awt.granny.source" || state.Version != 1 ||
            state.SourceLocation is not { } location || location.AssetReference is not { } reference ||
            !string.Equals(location.SourceIdentity, identity, StringComparison.Ordinal))
        {
            return null;
        }
        using var payload = JsonDocument.Parse(state.PayloadJson);
        return payload.RootElement.TryGetProperty("role", out var role) &&
            role.ValueKind == JsonValueKind.String && role.GetString() == "animation" ? reference : null;
    }

    /// <summary>Finds the single valid composition-v2 placement owning the exact animation before reading that source's extras.</summary>
    /// <param name="metadata">The composed scene's original extras.</param>
    /// <param name="clipIndex">The selected composed clip.</param>
    /// <param name="scene">The composed animation and native-state domains used to validate ranges without overflow.</param>
    /// <returns>The owning source filename, or null for absent, malformed, unsupported or ambiguous ownership.</returns>
    private static string? ComposedAnimationSourceLabel(JsonElement metadata, int clipIndex, ModelDocument scene)
    {
        var clipCount = scene.Animations.Count;
        if (metadata.ValueKind != JsonValueKind.Object ||
            !metadata.TryGetProperty("multitoolComposition", out var composition) ||
            composition.ValueKind != JsonValueKind.Object ||
            !composition.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var versionNumber) || versionNumber != 2 ||
            !composition.TryGetProperty("sources", out var sources) || sources.ValueKind != JsonValueKind.Array ||
            !composition.TryGetProperty("placements", out var placements) || placements.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var owner = -1;
        var nativeOffset = 0;
        var nativeCount = 0;
        foreach (var placement in placements.EnumerateArray())
        {
            if (placement.ValueKind != JsonValueKind.Object ||
                !placement.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.Number ||
                !source.TryGetInt32(out var sourceIndex) ||
                sourceIndex < 0 || sourceIndex >= sources.GetArrayLength() ||
                !placement.TryGetProperty("ranges", out var ranges) || ranges.ValueKind != JsonValueKind.Object ||
                !ranges.TryGetProperty("animations", out var range) || range.ValueKind != JsonValueKind.Array || range.GetArrayLength() != 2 ||
                range[0].ValueKind != JsonValueKind.Number || range[1].ValueKind != JsonValueKind.Number ||
                !range[0].TryGetInt32(out var offset) || !range[1].TryGetInt32(out var count) ||
                offset < 0 || count < 0 || offset > clipCount || count > clipCount - offset)
            {
                return null;
            }
            if (clipIndex < offset || clipIndex - offset >= count)
            {
                continue;
            }
            if (owner >= 0)
            {
                return null;
            }
            owner = sourceIndex;
            if (scene.NativeStates.Count > 0 &&
                (!ranges.TryGetProperty("nativeStates", out var nativeRange) ||
                    nativeRange.ValueKind != JsonValueKind.Array || nativeRange.GetArrayLength() != 2 ||
                    nativeRange[0].ValueKind != JsonValueKind.Number || nativeRange[1].ValueKind != JsonValueKind.Number ||
                    !nativeRange[0].TryGetInt32(out nativeOffset) || !nativeRange[1].TryGetInt32(out nativeCount) ||
                    nativeOffset < 0 || nativeCount < 0 || nativeOffset > scene.NativeStates.Count ||
                    nativeCount > scene.NativeStates.Count - nativeOffset))
            {
                return null;
            }
        }
        if (owner < 0 || sources[owner].ValueKind != JsonValueKind.Object ||
            !sources[owner].TryGetProperty("sourceExtrasJson", out var extras) || extras.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        try
        {
            using var sourceMetadata = JsonDocument.Parse(extras.GetString()!);
            var sourceFormat = sources[owner].TryGetProperty("sourceFormat", out var format) &&
                format.ValueKind == JsonValueKind.String ? format.GetString() : null;
            return AnimationSourceLabel(sourceMetadata.RootElement, scene.NativeStates, nativeOffset, nativeCount, sourceFormat);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Uses both source path separators without interpreting an artist-machine path as local authority.</summary>
    /// <param name="path">An original source identity or authored clip label.</param>
    /// <returns>The final path segment, preserving its original spelling.</returns>
    private static string FileLabel(string path) => path[(Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1)..];

    /// <summary>Retains missing-art and direct-GLB guidance without asserting that an unassociated file is unused.</summary>
    /// <param name="request">The selected source family.</param>
    /// <param name="result">The observed preparation and import outcome.</param>
    /// <param name="engineClass">The known class association, or null.</param>
    /// <param name="nativeUnsupportedReason">An optional post-import renderer limitation.</param>
    /// <returns>Deferred localized notes, or null when there is no contextual note.</returns>
    private static DocumentText? Note(ModelPreviewRequest request, ModelPreviewPreparation result,
        string? engineClass, string? nativeUnsupportedReason)
    {
        if (request.Source == ModelSource.Glb)
        {
            var reason = result.NativeUnsupportedReason ?? nativeUnsupportedReason;
            return reason is null ? Text("GlbDirect") : Text("GlbUnsupported", DocumentText.Raw(reason));
        }
        DocumentText? note = request.Source == ModelSource.Ase && string.IsNullOrWhiteSpace(engineClass)
            ? Text("NoKnownClass") : null;
        if (result.Document is { Textures.Count: 0 } || result.SharedScene is { Images.Count: 0 })
        {
            var textureNote = Text(request.Source switch
            {
                ModelSource.Ase => "NoTextureAse",
                ModelSource.Shape => "NoTextureShape",
                ModelSource.Granny1 => "NoTextureGranny1",
                ModelSource.Granny2 => "NoTextureGranny2",
                _ => "NoTexture"
            });
            note = note is null ? textureNote : Text("JoinNotes", note, textureNote);
        }
        return note;
    }

    /// <summary>Creates a localized field label with an explicit raw or localized value.</summary>
    /// <param name="key">The suffix in the model details resource family.</param>
    /// <param name="value">The immutable observed value.</param>
    /// <returns>A shared property row.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(Text(key), value);

    /// <summary>Preserves the existing invariant integer formatting of model fact values.</summary>
    /// <param name="value">The observed count or chunk identity.</param>
    /// <returns>Raw invariant numeric text.</returns>
    private static DocumentText Count(int value) => DocumentText.Raw(value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Creates a deferred application resource expression for live language changes.</summary>
    /// <param name="key">The model details resource suffix.</param>
    /// <param name="arguments">Immutable substitution values.</param>
    /// <returns>A shared localizable expression.</returns>
    private static DocumentText Text(string key, params object?[] arguments) => DocumentText.Resource("Models.Details." + key, arguments);
}
