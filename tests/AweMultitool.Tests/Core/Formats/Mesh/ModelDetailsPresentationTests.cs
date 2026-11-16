using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks portable model details against captured options and prepared content without opening sources or exporting them.</summary>
public sealed class ModelDetailsPresentationTests
{
    /// <summary>The prepared source identity wins over a UI selection path for both Granny generations.</summary>
    /// <param name="source">The selected Granny generation.</param>
    [Theory]
    [InlineData(ModelSource.Granny1)]
    [InlineData(ModelSource.Granny2)]
    public void ActualPreparedClipAndAllExistingCountsAreRetained(ModelSource source)
    {
        var request = new ModelPreviewRequest(source, "missing/body.grn", "body",
            AnimationPath: "selected.grn");
        var prepared = Preparation(animationSource: "resolved/actual-idle.grn", textured: true);
        var domain = Domain(prepared);
        var document = ModelDetailsPresentation.Create(domain, request, prepared);
        var facts = Values(document.Facts);

        Assert.Same(domain, document.Domain);
        Assert.Same(prepared, document.Domain.CatalogIdentity);
        Assert.Null(document.Target);
        Assert.Equal("body", document.Title.Resolve(Strings()));
        Assert.Equal("body.grn", facts["File"]);
        Assert.Equal(source == ModelSource.Granny1 ? "Granny 1" : "Granny 2", facts["Format"]);
        Assert.Equal("actual-idle.grn", facts["Animation"]);
        Assert.Equal("1,234", facts["Triangles"]);
        Assert.Equal("2", facts["Textures"]);
        Assert.Equal("3", facts["Bones"]);
        Assert.Equal("2", facts["Clips"]);
        Assert.Equal("7", facts["Frames"]);
        Assert.Equal(request.Path, Values(document.Properties)["Source path"]);
        Assert.Null(document.Note);
        prepared.Document!.Textures.Clear();
        Assert.Equal("2", Values(document.Facts)["Textures"]);
    }

    /// <summary>Animation labels depend on captured workflow options rather than combo-box indices or unrelated rows.</summary>
    /// <param name="source">Either supported Granny generation with the same explicit own-clip choice.</param>
    [Theory]
    [InlineData(ModelSource.Granny1)]
    [InlineData(ModelSource.Granny2)]
    public void BindOwnAndExplicitChoicesAreReportedFromTheRequest(ModelSource source)
    {
        var prepared = Preparation(textured: true);
        var domain = Domain(prepared);
        var request = new ModelPreviewRequest(source, "absent/body.grn", "body");
        Assert.Equal("Bind pose", Values(ModelDetailsPresentation.Create(domain, request, prepared).Facts)["Animation"]);
        var own = ModelDetailsPresentation.Create(domain, request with { AnimateOwnAnimation = true }, prepared);
        Assert.Equal("Own file", Values(own.Facts)["Animation"]);
        Assert.NotEqual(own.Facts[2].Value.Resolve(Strings()), own.Facts[2].Value.Resolve(Strings(pseudo: true)));
        var selected = ModelDetailsPresentation.Create(domain, request with { AnimationPath = "absent/selected.grn" }, prepared);
        Assert.Equal("selected.grn", Values(selected.Facts)["Animation"]);
        Assert.Equal(selected.Facts[2].Value.Resolve(Strings()), selected.Facts[2].Value.Resolve(Strings(pseudo: true)));
    }

    /// <summary>A source-initial idle's retained Shared identity wins over default or stale request choices.</summary>
    /// <param name="source">The Granny generation whose adapter retains the same source metadata field.</param>
    [Theory]
    [InlineData(ModelSource.Granny1)]
    [InlineData(ModelSource.Granny2)]
    public void SharedPreparedIdleIdentityWinsOverRequest(ModelSource source)
    {
        var prepared = SharedPreparation("idle1", "{\"aweAnimationSource\":\"resolved/SB_Idle1.GR2\"}");
        var request = new ModelPreviewRequest(source, "absent/SB_Model.GR2", "SB_Model");
        var domain = Domain(prepared);
        var initial = ModelDetailsPresentation.Create(domain, request, prepared);
        var selected = ModelDetailsPresentation.Create(domain,
            request with { AnimationPath = "stale/selected.gr2", AnimateOwnAnimation = true }, prepared);

        Assert.Equal("SB_Idle1.GR2", Values(initial.Facts)["Animation"]);
        Assert.Equal("SB_Idle1.GR2", Values(selected.Facts)["Animation"]);
        Assert.Equal("1", Values(initial.Facts)["Clips"]);
        Assert.Equal("SB_Idle1.GR2", initial.Facts[2].Value.Resolve(Strings(pseudo: true)));
    }

    /// <summary>Prepared clip names remain authoritative when no external animation identity was retained.</summary>
    /// <param name="source">The selected Granny family.</param>
    [Theory]
    [InlineData(ModelSource.Granny1)]
    [InlineData(ModelSource.Granny2)]
    public void SharedPreparedClipNameIsNotReportedAsBindPose(ModelSource source)
    {
        var prepared = SharedPreparation("source idle1");
        var request = new ModelPreviewRequest(source, "absent/body.gr2", "body");
        var details = ModelDetailsPresentation.Create(Domain(prepared), request, prepared);

        Assert.Equal("source idle1", Values(details.Facts)["Animation"]);
        Assert.Equal("1", Values(details.Facts)["Clips"]);
    }

    /// <summary>An actually static Shared scene cannot claim animation from request options or stale source metadata.</summary>
    /// <param name="own">Whether the stale request asks for own-file animation.</param>
    /// <param name="selected">An optional stale external animation selection.</param>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "stale/selected.gr2")]
    public void SharedSceneWithoutClipsReportsBindPose(bool own, string? selected)
    {
        var prepared = SharedPreparation(null, "{\"aweAnimationSource\":\"stale/idle1.gr2\"}");
        var request = new ModelPreviewRequest(ModelSource.Granny2, "absent/body.gr2", "body",
            AnimationPath: selected, AnimateOwnAnimation: own);
        var details = ModelDetailsPresentation.Create(Domain(prepared), request, prepared);

        Assert.Equal("Bind pose", Values(details.Facts)["Animation"]);
        Assert.Equal("0", Values(details.Facts)["Clips"]);
    }

    /// <summary>An unnamed own-file Shared clip retains the explicit localized choice as its display fallback.</summary>
    [Fact]
    public void UnnamedSharedOwnClipRetainsOwnFileCaption()
    {
        var prepared = SharedPreparation("");
        var request = new ModelPreviewRequest(ModelSource.Granny2, "absent/body.gr2", "body",
            AnimateOwnAnimation: true);
        var details = ModelDetailsPresentation.Create(Domain(prepared), request, prepared);

        Assert.Equal("Own file", Values(details.Facts)["Animation"]);
        Assert.Equal("1", Values(details.Facts)["Clips"]);
        Assert.NotEqual(details.Facts[2].Value.Resolve(Strings()), details.Facts[2].Value.Resolve(Strings(pseudo: true)));
    }

    /// <summary>Missing ASE association is stated conservatively, and both contextual notes remain live-localizable.</summary>
    [Fact]
    public void UnknownClassAndMissingTextureNotesDoNotInventUsageClaims()
    {
        var prepared = Preparation();
        var request = new ModelPreviewRequest(ModelSource.Ase, "absent/authored.ase", "authored label");
        var document = ModelDetailsPresentation.Create(Domain(prepared), request, prepared);
        var facts = Values(document.Facts);
        Assert.Equal(Strings().GetString("Models.Details.NoneKnown"), facts["Engine class"]);
        Assert.DoesNotContain("Bones", facts.Keys);
        Assert.DoesNotContain("Clips", facts.Keys);
        Assert.NotNull(document.Note);
        var english = document.Note.Resolve(Strings());
        Assert.Contains("No known engine class association", english);
        Assert.Contains("No game texture was resolved", english);
        Assert.DoesNotContain("unused", english, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nothing in the game", english, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(english, document.Note.Resolve(Strings(pseudo: true)));
        Assert.Equal("authored label", document.Title.Resolve(Strings(pseudo: true)));
    }

    /// <summary>Source-specific texture explanations and OMT occurrence fields survive the native details adapter.</summary>
    /// <param name="source">The parser family whose original missing-art note is retained.</param>
    /// <param name="noteFragment">The source-specific wording expected in the resource catalog.</param>
    [Theory]
    [InlineData(ModelSource.Shape, "This OMT shape")]
    [InlineData(ModelSource.Granny1, "this Granny 1 model")]
    [InlineData(ModelSource.Granny2, "this Granny 2 model")]
    public void MissingTextureReasonsPreserveSourceMeaning(ModelSource source, string noteFragment)
    {
        var prepared = Preparation(frames: 1);
        var document = ModelDetailsPresentation.Create(Domain(prepared),
            new ModelPreviewRequest(source, "absent/container.omt", "shape", ChunkId: 417), prepared);
        Assert.Contains(noteFragment, document.Note!.Resolve(Strings()));
        var facts = Values(document.Facts);
        Assert.DoesNotContain("Frames", facts.Keys);
        if (source == ModelSource.Shape)
        {
            Assert.Equal("container.omt", facts["Container"]);
            Assert.Equal("417", facts["Chunk"]);
            Assert.DoesNotContain("File", facts.Keys);
        }
    }

    /// <summary>Verified class IDs supply titles without manufacturing character names; evidence values never localize.</summary>
    [Fact]
    public void CharacterIdentifiersAndRegistrationEvidenceStayRaw()
    {
        var prepared = Preparation();
        var binding = new GamAnimationBinding(GamGame.JimmyNegatron, "3AIJ", "C3DAIJimmy",
            new GamAnimationRegistration("IDLE", "jimmyidle.grn", "0x416f4e", "0x416af0", true),
            "Neutron2.exe", "absent/Neutron2.exe", new string('a', 64));
        var request = new ModelPreviewRequest(ModelSource.Granny1, "absent/jimmybase.grn", "jimmybase");
        var document = ModelDetailsPresentation.Create(Domain(prepared), request, prepared, character: binding);
        Assert.Equal("3AIJ", document.Title.Resolve(Strings()));
        Assert.Equal("3AIJ", document.Title.Resolve(Strings(pseudo: true)));
        var properties = Values(document.Properties);
        Assert.Equal("3AIJ", properties["Native identifier"]);
        Assert.Equal("C3DAIJimmy", properties["Engine class"]);
        Assert.Equal("jimmyidle.grn", properties["Idle animation"]);
        Assert.Equal("IDLE", properties["Idle role"]);
        Assert.Equal(binding.Registration.Site, properties["Registration address"]);
        Assert.Equal(binding.Registration.Function, properties["Registration function"]);
        Assert.Equal(binding.ExecutableSha256, properties["Executable SHA-256"]);
        Assert.All(document.Properties, property =>
            Assert.Equal(property.Value.Resolve(Strings()), property.Value.Resolve(Strings(pseudo: true))));
        var unverified = ModelDetailsPresentation.Create(Domain(prepared), request, prepared,
            character: binding with { Registration = binding.Registration with { Verified = false } });
        Assert.Equal("jimmybase", unverified.Title.Resolve(Strings()));
        Assert.DoesNotContain("Native identifier", Values(unverified.Properties).Keys);
    }

    /// <summary>In-memory direct GLB results retain imported counts and localized fallback guidance without another export.</summary>
    [Fact]
    public void DirectGlbPreservesImportedFactsAndNativeFailureReason()
    {
        var model = new LegacyModelDocument { Name = "triangle", SourceKind = ModelSourceKind.Ase };
        model.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "face", MaterialIndex = 0, Indices = [0, 1, 2],
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        model.Meshes.Add(mesh);
        model.Nodes.Add(new ModelNode { Name = "triangle", MeshIndex = 0 });
        model.Scenes.Add(new ModelScene { Name = "scene", RootNodeIndices = { 0 } });
        var bytes = GltfModelExporter.BuildGlbBytes(model).GlbBytes!;
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "triangle", "absent/source.glb", TestContext.Current.CancellationToken);
        Assert.NotNull(prepared.SharedScene);
        var request = new ModelPreviewRequest(ModelSource.Glb, "absent/source.glb", "triangle");
        var document = ModelDetailsPresentation.Create(Domain(prepared), request, prepared);
        var facts = Values(document.Facts);
        Assert.Equal("glTF binary (loaded directly)", facts["Format"]);
        Assert.Equal("1", facts["Triangles"]);
        Assert.Equal("0", facts["Textures"]);
        Assert.Equal("0", facts["Bones"]);
        Assert.Equal("0", facts["Clips"]);
        Assert.Contains("imported directly", document.Note!.Resolve(Strings()));
        const string reason = "unsupported {source-specific feature}";
        var unsupported = ModelDetailsPresentation.Create(Domain(prepared), request, prepared, nativeUnsupportedReason: reason);
        Assert.Contains(reason, unsupported.Note!.Resolve(Strings()));
        Assert.Contains("Original GLB bytes are preserved", unsupported.Note.Resolve(Strings()));
        Assert.NotEqual(unsupported.Note.Resolve(Strings()), unsupported.Note.Resolve(Strings(pseudo: true)));
    }

    /// <summary>Changed appearance and clip facts retain the caller's exact occurrence without retaining old values.</summary>
    [Fact]
    public void SameOccurrenceRetainsIdentityWhenRecipeFactsChange()
    {
        var prepared = Preparation(textured: true);
        var domain = Domain(prepared);
        var target = new InspectionTarget(domain, 0);
        var request = new ModelPreviewRequest(ModelSource.Granny2, "absent/body.gr2", "body");
        var before = ModelDetailsPresentation.Create(domain, request, prepared, target: target);
        var changed = Preparation(animationSource: "resolved/next.grn", textured: true, frames: 3);
        var after = ModelDetailsPresentation.Create(domain,
            request with { AnimationPath = "absent/next.grn", BfbbOutfitSource = "./outfit4_Model.GR2" }, changed,
            target: target);

        Assert.Same(domain, before.Domain);
        Assert.Same(domain, after.Domain);
        Assert.Same(target, before.Target);
        Assert.Same(target, after.Target);
        Assert.Equal("Bind pose", Values(before.Facts)["Animation"]);
        Assert.Equal("next.grn", Values(after.Facts)["Animation"]);
        Assert.Equal("7", Values(before.Facts)["Frames"]);
        Assert.Equal("3", Values(after.Facts)["Frames"]);
    }

    /// <summary>Equal source fields or occurrence ordinals cannot smuggle an old binding into a new document.</summary>
    /// <param name="generation">Either identical source fields in a fresh binding or the next source generation.</param>
    [Theory]
    [InlineData(3L)]
    [InlineData(4L)]
    public void OtherBindingWithSameOccurrenceCannotBeUsedAsDetailsTarget(long generation)
    {
        var prepared = Preparation();
        var original = Domain(prepared);
        var target = new InspectionTarget(original, 0);
        var next = new InspectionDomain(original.SourceIdentity, generation, original.CatalogIdentity,
            original.ProviderIdentity, original.GranularityIdentity, 1);
        var request = new ModelPreviewRequest(ModelSource.Granny2, "absent/body.gr2", "body");

        var error = Assert.Throws<ArgumentException>(() =>
            ModelDetailsPresentation.Create(next, request, prepared, target: target));
        Assert.Equal("target", error.ParamName);
        var currentTarget = new InspectionTarget(next, 0);
        var document = ModelDetailsPresentation.Create(next, request, prepared, target: currentTarget);
        Assert.Same(next, document.Domain);
        Assert.Same(currentTarget, document.Target);
        Assert.NotEqual(target, currentTarget);
        Assert.Equal(original.SourceIdentity, next.SourceIdentity);
        Assert.Equal("body", document.Title.Resolve(Strings()));
    }

    /// <summary>Retains a minimal validated Shared pose with an optional real transform clip and source identity.</summary>
    /// <param name="clipName">The prepared clip name, or null for an actually static scene.</param>
    /// <param name="extras">Optional retained adapter metadata.</param>
    /// <returns>An owned preparation that does not read sources or encode output.</returns>
    private static ModelPreviewPreparation SharedPreparation(string? clipName, string? extras = null)
    {
        SceneAnimation[] animations = clipName is null ? [] :
        [
            new(clipName, [], transformTracks:
                [new SceneTransformTrack(0, SceneTransformProperty.Translation, [0, 1], [0, 0, 0, 1, 0, 0])],
                durationSeconds: 1)
        ];
        var scene = new ModelDocument("Granny2", "body", [new SceneDefinition("body", [0])],
            [new SceneNode("root", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One))], [],
            animations: animations, extrasJson: extras);
        return ModelPreviewPreparation.FromScene(scene, clipName is null ? 1 : 2, TestContext.Current.CancellationToken);
    }

    /// <summary>Creates existing model metadata with an exporter that must never be invoked by presentation.</summary>
    /// <param name="animationSource">Optional actual prepared clip identity.</param>
    /// <param name="textured">Whether two prepared textures are present.</param>
    /// <param name="frames">The already observed animation frame count.</param>
    /// <returns>A source-independent preparation containing only the facts under test.</returns>
    private static ModelPreviewPreparation Preparation(string? animationSource = null, bool textured = false, int frames = 7)
    {
        var document = new LegacyModelDocument { Name = "body", SourceKind = ModelSourceKind.Granny1,
            AnimationSourceIdentity = animationSource, TriangleCount = 1234 };
        document.Skins.Add(new ModelSkin { Name = "skin", JointNodeIndices = [0, 1, 2],
            InverseBindMatrices = [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity] });
        document.SkeletalAnimations.Add(new ModelSkeletalAnimation { Name = "one" });
        document.SkeletalAnimations.Add(new ModelSkeletalAnimation { Name = "two" });
        if (textured)
        {
            document.Textures.Add(new ModelTexture { Name = "one", PngBytes = [] });
            document.Textures.Add(new ModelTexture { Name = "two", PngBytes = [] });
        }
        return new ModelPreviewPreparation(document, frames,
            export: _ => throw new InvalidOperationException("Details must not invoke an exporter."));
    }

    /// <summary>Creates caller-owned source markers without turning display names or paths into identities.</summary>
    /// <param name="prepared">The exact catalog marker for these details.</param>
    /// <returns>A source domain with an existing single-occurrence mapping.</returns>
    private static InspectionDomain Domain(ModelPreviewPreparation prepared) => new(new object(), 3, prepared, new object(), new object(), 1);

    /// <summary>Resolves immutable fact/property rows through the distributed application catalog.</summary>
    /// <param name="rows">The observed details rows.</param>
    /// <returns>Resolved English labels and values.</returns>
    private static Dictionary<string, string> Values(IEnumerable<DocumentProperty> rows)
    {
        var strings = Strings();
        return rows.ToDictionary(row => row.Name.Resolve(strings), row => row.Value.Resolve(strings));
    }

    /// <summary>Uses real embedded resources so missing integration keys fail the adapter's tests.</summary>
    /// <param name="pseudo">Whether resource expressions are expanded for live-localization checks.</param>
    /// <returns>The selected application catalog.</returns>
    private static IStringCatalog Strings(bool pseudo = false) => AppStrings.Create(CultureInfo.GetCultureInfo("en-US"), pseudo);
}
