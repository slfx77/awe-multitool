using System.Globalization;
using System.Text.Json;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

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
            if (scene.ExtrasJson is { } extras)
            {
                using var metadata = JsonDocument.Parse(extras);
                if (metadata.RootElement.TryGetProperty("aweAnimationSource", out var source) &&
                    source.ValueKind == JsonValueKind.String && source.GetString() is { Length: > 0 } identity)
                {
                    return DocumentText.Raw(Path.GetFileName(identity));
                }
            }
            if (!string.IsNullOrWhiteSpace(scene.Animations[0].Name))
            {
                return DocumentText.Raw(scene.Animations[0].Name);
            }
        }
        var clip = result.Document?.AnimationSourceIdentity ?? request.AnimationPath;
        if (clip is not null) return DocumentText.Raw(Path.GetFileName(clip));
        return Text(request.Source is ModelSource.Granny1 or ModelSource.Granny2 && request.AnimateOwnAnimation
            ? "OwnAnimation" : "BindPose");
    }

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
