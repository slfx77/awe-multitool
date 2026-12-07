// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks source-qualified display direction independently of labels, geometry conversion and native rendering.</summary>
public sealed class ModelSourceFacingTests(TestPaths paths)
{
    private const string OriginalDigest = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
    private const string EmployeeDigest = "a1be9efc1424332c27e4631019fed61006f6bfc058e755f5afa21d20b3cb0877";
    private const string OtherDigest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string MovieSpongeBobDigest = "df7790c722a5564094f6f227b92deb9efc77eed729ee46b8c5ed0ae71d032d07";
    private const string MoviePatrickDigest = "823dcd40c36b1eddabc366e21b4a5a25c3a3376f46705c4891b0455a73320c58";

    /// <summary>The EOM studio key supplies direct light to the independently measured front without moving the source.</summary>
    /// <param name="format">Either original-reader identity that retains the same consumed model digest.</param>
    [Theory]
    [InlineData("Granny1")]
    [InlineData("awt.grn")]
    public void EomViewerKeyLightsMeasuredFrontWithoutChangingSource(string format)
    {
        var scene = Source(format, "renamed.bin", EmployeeDigest);
        var originalTransform = scene.Nodes[0].LocalTransform;
        var light = Assert.IsType<Vector3>(ModelSourceFacing.ResolvePreviewLightDirection(scene));
        var before = Vector3.Normalize(new Vector3(-0.4f, 0.8f, -0.6f));
        var after = Vector3.Normalize(light);

        Assert.Equal(0, MathF.Max(Vector3.Dot(Vector3.UnitZ, before), 0));
        Assert.InRange(Vector3.Dot(Vector3.UnitZ, after), 0.55f, 0.56f);
        Assert.Equal(before.X, after.X);
        Assert.Equal(before.Y, after.Y);
        Assert.Equal(originalTransform, scene.Nodes[0].LocalTransform);
        Assert.Equal(EmployeeDigest, scene.SourceProvenance!.Sha256);
    }

    /// <summary>Known other actors and incomplete source evidence retain the existing Shared default direction.</summary>
    /// <param name="problem">The missing, incompatible or independently scoped source evidence.</param>
    [Theory]
    [InlineData("different-bytes")]
    [InlineData("missing-digest")]
    [InlineData("bfbb")]
    [InlineData("wrong-generation")]
    [InlineData("different-format")]
    [InlineData("unknown-axes")]
    [InlineData("different-front")]
    [InlineData("unnormalized")]
    public void OtherSourcesKeepDefaultViewerIllumination(string problem)
    {
        var format = problem switch
        {
            "bfbb" or "wrong-generation" => "Granny2",
            "different-format" => "glTF2",
            _ => "Granny1"
        };
        var digest = problem switch
        {
            "different-bytes" => OtherDigest,
            "missing-digest" => null,
            "bfbb" => OriginalDigest,
            _ => EmployeeDigest
        };
        var basis = problem switch
        {
            "unknown-axes" => SceneSourceBasis.Unknown,
            "different-front" => new SceneSourceBasis(Vector3.UnitY, -Vector3.UnitZ, normalizedByReader: true),
            "unnormalized" => new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, normalizedByReader: false),
            _ => null
        };
        Assert.Null(ModelSourceFacing.ResolvePreviewLightDirection(Source(format, "SB_Model.grn", digest, basis)));
    }

    /// <summary>The original byte digest, not an SB-like filename, qualifies its measured character front.</summary>
    /// <param name="format">The existing physical or registered Granny identifier.</param>
    /// <param name="digest">The independently captured actor's original byte identity.</param>
    [Theory]
    [InlineData("Granny2", OriginalDigest)]
    [InlineData("awt.gr2", OriginalDigest)]
    [InlineData("Granny1", EmployeeDigest)]
    [InlineData("awt.grn", EmployeeDigest)]
    [InlineData("Granny2", MovieSpongeBobDigest)]
    [InlineData("awt.gr2", MovieSpongeBobDigest)]
    [InlineData("Granny2", MoviePatrickDigest)]
    [InlineData("awt.gr2", MoviePatrickDigest)]
    public void ExactConsumedSourceUsesMeasuredFrontDespiteFilename(string format, string digest)
    {
        var scene = Source(format, "completely-renamed.bin", digest);

        var axes = Assert.IsType<(Vector3 Facing, Vector3 Up)>(ModelSourceFacing.Resolve(scene));

        Assert.Equal(Vector3.UnitZ, axes.Facing);
        Assert.Equal(Vector3.UnitY, axes.Up);
        Assert.Equal("completely-renamed.bin", scene.SourceProvenance!.RelativePath);
    }

    /// <summary>Names, broad format and coordinate declarations never qualify unrelated bytes or unknown source axes.</summary>
    /// <param name="problem">The missing or contradictory source evidence.</param>
    [Theory]
    [InlineData("different-bytes")]
    [InlineData("missing-digest")]
    [InlineData("different-format")]
    [InlineData("unknown-axes")]
    [InlineData("different-front")]
    public void UnqualifiedInputsRetainNoFacingAuthority(string problem)
    {
        string? digest;
        switch (problem)
        {
            case "missing-digest": digest = null; break;
            case "different-bytes": digest = OtherDigest; break;
            default: digest = OriginalDigest; break;
        }
        SceneSourceBasis? basis;
        switch (problem)
        {
            case "unknown-axes": basis = SceneSourceBasis.Unknown; break;
            case "different-front": basis = new SceneSourceBasis(Vector3.UnitY, -Vector3.UnitZ, normalizedByReader: true); break;
            default: basis = null; break;
        }
        var scene = Source(problem == "different-format" ? "glTF2" : "Granny2", "SB_Model.GR2", digest, basis);

        Assert.Null(ModelSourceFacing.Resolve(scene));
    }

    /// <summary>A digest under the wrong Granny generation cannot borrow another source's framing policy.</summary>
    /// <param name="format">The incompatible physical or registered source format.</param>
    /// <param name="digest">The exact actor bytes from the other generation.</param>
    [Theory]
    [InlineData("Granny1", OriginalDigest)]
    [InlineData("awt.grn", OriginalDigest)]
    [InlineData("Granny2", EmployeeDigest)]
    [InlineData("awt.gr2", EmployeeDigest)]
    [InlineData("Granny1", MovieSpongeBobDigest)]
    [InlineData("awt.grn", MoviePatrickDigest)]
    public void KnownDigestRequiresItsActualSourceFormat(string format, string digest) =>
        Assert.Null(ModelSourceFacing.Resolve(Source(format, "SB_Model.grn", digest)));

    /// <summary>A Movie body faces front alone and dressed, without borrowing the BFBB rig's measured portrait region.</summary>
    /// <param name="digest">The exact Movie body bytes.</param>
    [Theory]
    [InlineData(MovieSpongeBobDigest)]
    [InlineData(MoviePatrickDigest)]
    public void MovieBodiesFaceFrontButAreNotTheBfbbRig(string digest)
    {
        var body = Source("awt.gr2", "body.bin", digest);
        var dressed = Composed(body, Source("awt.gr2", "item.bin", OtherDigest));
        var itemAsBase = Composed(Source("awt.gr2", "item.bin", OtherDigest), Source("awt.gr2", "body.bin", digest));

        Assert.Equal((Vector3.UnitZ, Vector3.UnitY), Assert.IsType<(Vector3, Vector3)>(ModelSourceFacing.Resolve(body)));
        Assert.Equal((Vector3.UnitZ, Vector3.UnitY), Assert.IsType<(Vector3, Vector3)>(ModelSourceFacing.Resolve(dressed)));
        Assert.Null(ModelSourceFacing.Resolve(itemAsBase));
        Assert.False(ModelSourceFacing.IsBfbbSpongeBob(body));
        Assert.False(ModelSourceFacing.IsBfbbSpongeBob(dressed));
        Assert.False(BfbbPortraitBinding.IsCandidate(body));
        Assert.False(BfbbPortraitBinding.IsCandidate(dressed));
        Assert.Null(BfbbPortraitBinding.ResolveNodes(dressed, TestContext.Current.CancellationToken));
    }

    /// <summary>The BFBB body stays the only candidate for its measured rig, alone and under an outfit.</summary>
    [Fact]
    public void BfbbBodyRemainsTheOnlyMeasuredRigCandidate()
    {
        var body = Source("awt.gr2", "body.bin", OriginalDigest);
        var dressed = Composed(body, Source("awt.gr2", "outfit.bin", OtherDigest));

        Assert.True(ModelSourceFacing.IsBfbbSpongeBob(body));
        Assert.True(ModelSourceFacing.IsBfbbSpongeBob(dressed));
        Assert.True(BfbbPortraitBinding.IsCandidate(dressed));
        Assert.False(ModelSourceFacing.IsBfbbSpongeBob(Source("awt.gr2", "other.bin", OtherDigest)));
        Assert.False(ModelSourceFacing.IsBfbbSpongeBob(Source("awt.grn", "employee.bin", EmployeeDigest)));
    }

    /// <summary>Existing composition metadata follows the unique base source; an outfit's digest cannot substitute for it.</summary>
    [Fact]
    public void CompositionUsesOnlyItsUniqueOriginalBase()
    {
        var actor = Composed(Source("awt.gr2", "renamed-base.bin", OriginalDigest),
            Source("awt.gr2", "outfit.bin", OtherDigest));
        var reversed = Composed(Source("awt.gr2", "SB_Model.GR2", OtherDigest),
            Source("awt.gr2", "outfit.bin", OriginalDigest));

        Assert.Equal((Vector3.UnitZ, Vector3.UnitY), Assert.IsType<(Vector3, Vector3)>(ModelSourceFacing.Resolve(actor)));
        Assert.Null(ModelSourceFacing.Resolve(reversed));
    }

    /// <summary>The actual retained-reader asset identity replacement leaves internal composition authority and both camera recipes intact.</summary>
    [Fact]
    public void OuterAssetIdentityPreservesMeasuredFrontAndCameraRecipes()
    {
        var actor = Composed(Source("awt.gr2", "base.bin", OriginalDigest), Source("awt.gr2", "outfit.bin", OtherDigest));
        var reference = new AssetReference("folder-fixture", "SB_Model.GR2");
        var assetIdentity = JsonSerializer.Serialize(reference, ArchiveModelIdentityContext.Default.AssetReference);
        var identified = Copy(actor, actor.ExtrasJson!, actor.SourceFormat, assetIdentity);
        var bounds = new Bounds3(new Vector3(-4, -2, -3), new Vector3(3, 6, 2));

        Assert.NotEqual(actor.SourceIdentity, identified.SourceIdentity);
        Assert.Equal(assetIdentity, identified.SourceIdentity);
        Assert.Equal(actor.ExtrasJson, identified.ExtrasJson);
        Assert.Equal((Vector3.UnitZ, Vector3.UnitY), Assert.IsType<(Vector3, Vector3)>(ModelSourceFacing.Resolve(identified)));
        var viewer = NativeModelPreviewAdmission.Frame(identified, bounds, .75f).CreateFrame(.75f, 1);
        var portrait = ModelPortraitFraming.CreateFullModel(identified, bounds, .75f);
        var capture = CaptureCameraPolicy.Framed(identified, bounds, isLevel: false, .75f);
        Assert.Equal(viewer.ViewProjection, capture.ViewProjection);
        Assert.True(Vector3.Dot(viewer.Pose.Position - bounds.Center, Vector3.UnitZ) > 0);
        Assert.True(Vector3.Dot(portrait.Pose.Position - bounds.Center, Vector3.UnitZ) > 0);
        Assert.True(Project(viewer, bounds.Center + Vector3.UnitZ).X < Project(viewer, bounds.Center).X);
        Assert.True(Project(portrait, bounds.Center + Vector3.UnitZ).X > Project(portrait, bounds.Center).X);
    }

    /// <summary>Existing immutable document admission rejects invalid JSON before any display profile can inspect it.</summary>
    [Fact]
    public void InvalidExtrasAreRejectedByExistingDocumentAdmission()
    {
        var scene = Source("Granny2", "actor.bin", OriginalDigest);

        Assert.ThrowsAny<JsonException>(() => Copy(scene, "{", "awt.bfbb.appearance"));
        Assert.Throws<ArgumentException>(() => Copy(scene, "[]", "awt.bfbb.appearance"));
    }

    /// <summary>Contradictory composition metadata or a rotated placement cannot claim the measured standalone front.</summary>
    /// <param name="problem">The independently invalidated identity, range or placement witness.</param>
    [Theory]
    [InlineData("duplicate-base")]
    [InlineData("wrong-source")]
    [InlineData("negative-index")]
    [InlineData("node-range-overflow")]
    [InlineData("scene-range-overflow")]
    [InlineData("wrong-base-identity")]
    [InlineData("missing-binding")]
    [InlineData("unrelated-format")]
    [InlineData("rotated-placement")]
    [InlineData("malformed-sources")]
    [InlineData("missing-selection-identity")]
    [InlineData("empty-selection-identity")]
    [InlineData("blank-selection-identity")]
    [InlineData("nonstring-selection-identity")]
    public void MalformedOrUnrelatedCompositionDoesNotSupplyFacing(string problem)
    {
        var actor = Composed(Source("awt.gr2", "base.bin", OriginalDigest), Source("awt.gr2", "outfit.bin", OtherDigest),
            problem == "rotated-placement" ? Matrix4x4.CreateRotationY(MathF.PI / 2) : null);
        var extras = JsonNode.Parse(actor.ExtrasJson!)!.AsObject();
        var composition = extras["multitoolComposition"]!.AsObject();
        var placement = composition["placements"]![0]!.AsObject();
        switch (problem)
        {
            case "duplicate-base": composition["placements"]![1]!["identity"] = "base"; break;
            case "wrong-source": placement["source"] = 1; break;
            case "negative-index": placement["source"] = -1; break;
            case "node-range-overflow": placement["ranges"]!["nodes"] = new JsonArray(0, int.MaxValue); break;
            case "scene-range-overflow": placement["ranges"]!["scenes"] = new JsonArray(0, int.MaxValue); break;
            case "wrong-base-identity": extras["aweBfbbOutfitBinding"]!["baseSource"] = "other-original"; break;
            case "missing-binding": extras.Remove("aweBfbbOutfitBinding"); break;
            case "malformed-sources": composition["sources"] = "not-an-array"; break;
            case "missing-selection-identity": extras["aweBfbbOutfitBinding"]!.AsObject().Remove("selectionIdentity"); break;
            case "empty-selection-identity": extras["aweBfbbOutfitBinding"]!["selectionIdentity"] = ""; break;
            case "blank-selection-identity": extras["aweBfbbOutfitBinding"]!["selectionIdentity"] = "  "; break;
            case "nonstring-selection-identity": extras["aweBfbbOutfitBinding"]!["selectionIdentity"] = 1; break;
        }
        var changed = Copy(actor, extras.ToJsonString(), problem == "unrelated-format" ? "multitool.composition" : actor.SourceFormat);

        Assert.Null(ModelSourceFacing.Resolve(changed));
    }

    /// <summary>Fresh viewer projections face left while the independent thumbnail stays right-facing on the same facial side.</summary>
    /// <param name="format">The physical or exact registered reader identity.</param>
    /// <param name="perspective">Selects the fresh perspective viewer or its actual orthographic projection command.</param>
    /// <param name="digest">The independently captured actor's original byte identity.</param>
    [Theory]
    [InlineData("Granny2", false, OriginalDigest)]
    [InlineData("Granny2", true, OriginalDigest)]
    [InlineData("awt.gr2", false, OriginalDigest)]
    [InlineData("awt.gr2", true, OriginalDigest)]
    [InlineData("Granny1", false, EmployeeDigest)]
    [InlineData("Granny1", true, EmployeeDigest)]
    [InlineData("awt.grn", false, EmployeeDigest)]
    [InlineData("awt.grn", true, EmployeeDigest)]
    public void FreshViewerProjectionsFaceLeftWhileThumbnailsKeepRight(string format, bool perspective, string digest)
    {
        var scene = Source(format, "actor.bin", digest);
        var bounds = new Bounds3(new Vector3(-4, -2, -3), new Vector3(3, 6, 2));
        var initial = NativeModelPreviewAdmission.Frame(scene, bounds, .75f);
        var camera = perspective ? initial : CameraViewCommands.SetProjection(initial,
            CameraProjection.Orthographic, initial.Lens.VerticalExtent);
        var frame = camera.CreateFrame(.75f, 1);
        var center = Project(frame, bounds.Center);
        var front = Project(frame, bounds.Center + Vector3.UnitZ);

        Assert.Equal(perspective, frame.Lens.IsPerspective);
        Assert.Equal(initial.Pose.Position, camera.Pose.Position);
        Assert.Equal(initial.Pivot, camera.Pivot);
        Assert.True(Vector3.Dot(frame.Pose.Position - bounds.Center, Vector3.UnitZ) > 0, "The eye must be on the measured facial side.");
        Assert.True(front.X < center.X, "The fresh viewer's measured +Z facial front must point to screen-left.");
        Assert.True(front.Y < center.Y, "The original slight downward projection of the front is retained.");
        var capture = CaptureCameraPolicy.Framed(scene, bounds, isLevel: false, .75f);
        Assert.Equal(initial.CreateFrame(.75f, 1).ViewProjection, capture.ViewProjection);
        var portrait = ModelPortraitFraming.CreateFullModel(scene, bounds, .75f);
        Assert.False(portrait.Lens.IsPerspective);
        Assert.True(Vector3.Dot(portrait.Pose.Position - bounds.Center, Vector3.UnitZ) > 0);
        Assert.True(Project(portrait, bounds.Center + Vector3.UnitZ).X > Project(portrait, bounds.Center).X,
            "The independent thumbnail recipe must keep the character facing screen-right.");
        Assert.Empty(scene.Animations);
        Assert.Empty(scene.Skins);
        Assert.Null(ModelPortraitBinding.TryCreate(scene, TestContext.Current.CancellationToken));
        Assert.Equal(Matrix4x4.Identity, Assert.Single(scene.Nodes).LocalTransform);
    }

    /// <summary>Unqualified props and independently registered characters retain both existing full-model and viewer defaults.</summary>
    /// <param name="isCharacter">The existing caller role, unrelated to the new source profile.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnqualifiedFramingRemainsByteForByteEquivalent(bool isCharacter)
    {
        var scene = Source("Granny2", "prop.bin", OtherDigest);
        var bounds = new Bounds3(new Vector3(-4, -2, -3), new Vector3(3, 6, 2));

        var oldPortrait = ModelPortraitFraming.CreateFullModel(bounds, .75f, isCharacter);
        var portrait = ModelPortraitFraming.CreateFullModel(scene, bounds, .75f, isCharacter);
        var oldViewer = NativeModelPreviewAdmission.Frame(bounds, .75f);
        var viewer = NativeModelPreviewAdmission.Frame(scene, bounds, .75f);

        Assert.Equal(oldPortrait.ViewProjection, portrait.ViewProjection);
        Assert.Equal(oldViewer.CreateFrame(.75f, 1).ViewProjection, viewer.CreateFrame(.75f, 1).ViewProjection);
        Assert.Equal(oldViewer.Limits.MinimumDistance, viewer.Limits.MinimumDistance);
        Assert.Equal(oldViewer.Limits.MaximumDistance, viewer.Limits.MaximumDistance);
        Assert.Equal(oldViewer.Limits.MinimumOrthographicHeight, viewer.Limits.MinimumOrthographicHeight);
        Assert.Equal(oldViewer.Limits.MaximumOrthographicHeight, viewer.Limits.MaximumOrthographicHeight);
        Assert.Equal(CaptureCameraPolicy.Framed(bounds, false, .75f).ViewProjection,
            CaptureCameraPolicy.Framed(scene, bounds, false, .75f).ViewProjection);
    }

    /// <summary>A known actor does not override a level capture or invent bounds for an empty scene.</summary>
    /// <param name="isLevel">Whether to exercise the level camera rather than the empty-model fallback.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QualifiedCapturePreservesLevelAndEmptyDefaults(bool isLevel)
    {
        var scene = Source("Granny2", "actor.bin", OriginalDigest);
        var bounds = isLevel ? new Bounds3(new Vector3(-4, -2, -3), new Vector3(3, 6, 2)) : null;

        Assert.Equal(CaptureCameraPolicy.Framed(bounds, isLevel, .75f).ViewProjection,
            CaptureCameraPolicy.Framed(scene, bounds, isLevel, .75f).ViewProjection);
    }

    /// <summary>The physical loader records its actual original synthetic input, without granting character authority from its name.</summary>
    [Fact]
    public async Task LoaderRetainsDigestOfConsumedOriginalModel()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "SB_Model.GR2");
        var bytes = BfbbOutfitModelSourceTests.ModelBytes();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);

        var prepared = GrannyModelLoader.LoadPrepared(path, new GrannyTextureLibrary(directory.Root), cancellationToken: token);

        var scene = Assert.IsType<ModelDocument>(prepared?.SharedScene);
        var provenance = Assert.IsType<SceneSourceProvenance>(scene.SourceProvenance);
        Assert.Equal("SB_Model.GR2", provenance.RelativePath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), provenance.Sha256);
        Assert.Null(ModelSourceFacing.Resolve(scene));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, token));
    }

    /// <summary>The real EOM loader carries the original model digest through native preparation and the thumbnail camera.</summary>
    /// <remarks>The retained native EOM capture independently shows its front from positive world Z. This test checks
    /// same-read provenance and camera admission; native pixels and cache retirement are checked by GUI acceptance.</remarks>
    [Fact]
    public void OriginalEmployeeModelRetainsMeasuredFacingThroughNativePreparation()
    {
        var build = paths.Build(AweGame.EmployeeOfTheMonth);
        var path = build?.File("models/people/SB_Model.grn");
        Assert.SkipUnless(path is not null, "The original EOM SpongeBob model fixture is not staged.");
        using (var original = File.OpenRead(path))
        {
            Assert.InRange(original.Length, 1, 256 * 1024);
            Assert.Equal(EmployeeDigest, Convert.ToHexStringLower(SHA256.HashData(original)));
        }
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(15));
        var token = cancellation.Token;
        var prepared = GrannyModelLoader.LoadPrepared(path, new GrannyTextureLibrary(build!.InstalledDir), cancellationToken: token);
        var scene = Assert.IsType<ModelDocument>(prepared?.SharedScene);

        Assert.Equal(EmployeeDigest, scene.SourceProvenance?.Sha256);
        Assert.Equal("SB_Model.grn", scene.SourceProvenance?.RelativePath);
        Assert.Equal((Vector3.UnitZ, Vector3.UnitY), Assert.IsType<(Vector3, Vector3)>(ModelSourceFacing.Resolve(scene)));
        Assert.InRange(Vector3.Dot(Vector3.UnitZ, Vector3.Normalize(
            Assert.IsType<Vector3>(ModelSourceFacing.ResolvePreviewLightDirection(scene)))), 0.55f, 0.56f);
        Assert.Empty(scene.Animations);
        Assert.Null(ModelPortraitBinding.TryCreate(scene, token));
        var bounds = NativeModelPreviewAdmission.Measure(scene, token);
        var viewer = NativeModelPreviewAdmission.Frame(scene, bounds, 1).CreateFrame(1, 1);
        var portrait = ModelPortraitFraming.CreateFullModel(scene, bounds, 1);
        Assert.Equal(viewer.ViewProjection, CaptureCameraPolicy.Framed(scene, bounds, false, 1).ViewProjection);
        Assert.True(Vector3.Dot(viewer.Pose.Position - bounds.Center, Vector3.UnitZ) > 0);
        Assert.True(Vector3.Dot(portrait.Pose.Position - bounds.Center, Vector3.UnitZ) > 0);
    }

    /// <summary>The original face and back atlas patches locate the facial side in evaluated world geometry, independently of the display profile.</summary>
    /// <remarks>This single optional local fixture uses a 64 KiB source cap, a 15-second cancellation deadline,
    /// a 4 MiB pose workspace, at most eight draw instances and 4,096 total vertices. It checks CPU framing,
    /// not native pixels, cache delivery, anatomical binding or gaze.</remarks>
    [Fact]
    public void OriginalAtlasSurfacesAndBothCamerasAgreeOnFinalWorldFront()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        var path = build?.File("Models/People/sb/SB_Model.GR2");
        Assert.SkipUnless(path is not null, "The original SpongeBob model fixture is not staged.");
        AssertOriginalFixture(path);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(15));
        var token = cancellation.Token;
        var prepared = GrannyModelLoader.LoadPrepared(path, new GrannyTextureLibrary(build!.InstalledDir),
            cancellationToken: token);
        var scene = Assert.IsType<ModelDocument>(prepared?.SharedScene);
        Assert.Equal(OriginalDigest, scene.SourceProvenance?.Sha256);
        Assert.Empty(scene.Animations);
        var image = Assert.Single(scene.Images).CopyContent();
        Assert.InRange(image.Length, 1, 64 * 1024);
        // Pin the independently retained original atlas pixels; PNG compression is not a display invariant.
        using var decoded = SixLabors.ImageSharp.Image.Load<Rgba32>(image);
        Assert.Equal(256, decoded.Width);
        Assert.Equal(256, decoded.Height);
        var pixels = new byte[256 * 256 * 4];
        decoded.CopyPixelDataTo(pixels);
        Assert.Equal("b23de641f42c5d77262dedb74944a4f332e6ef2b9fec7089e9bf209cf2066575",
            Convert.ToHexStringLower(SHA256.HashData(pixels)));

        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 4L * 1024 * 1024, token);
        evaluator.EvaluateRest(pose, token);
        Assert.InRange(pose.Instances.Count, 1, 8);
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        double faceZ = 0, backZ = 0;
        int faceCount = 0, backCount = 0, totalVertices = 0;
        for (var instanceIndex = 0; instanceIndex < pose.Instances.Count; instanceIndex++)
        {
            var instance = pose.Instances[instanceIndex];
            var primitive = scene.Meshes[instance.MeshIndex].Primitives[instance.PrimitiveIndex];
            var materialIndex = Assert.IsType<int>(primitive.MaterialIndex);
            Assert.Equal(0, Assert.IsType<SceneTextureBinding>(scene.Materials[materialIndex].Texture).ImageIndex);
            var positions = pose.GetWorldPositions(instanceIndex).Span;
            Assert.Equal(primitive.Vertices.Count, positions.Length);
            totalVertices = checked(totalVertices + positions.Length);
            Assert.InRange(totalVertices, 1, 4_096);
            for (var vertexIndex = 0; vertexIndex < positions.Length; vertexIndex++)
            {
                token.ThrowIfCancellationRequested();
                var position = positions[vertexIndex];
                minimum = Vector3.Min(minimum, position);
                maximum = Vector3.Max(maximum, position);
                var uv = primitive.Vertices[vertexIndex].TexCoord;
                // These disjoint patches identify the face and back in the independently inspected, pinned atlas.
                // Position comes from complete rest evaluation, including the builder's outer Y-up transform.
                if (position.Y <= 65 || uv.Y < 0 || uv.Y >= .55f)
                {
                    continue;
                }
                if (uv.X >= 0 && uv.X < .44f)
                {
                    faceZ += position.Z;
                    faceCount++;
                }
                else if (uv.X > .56f && uv.X <= 1)
                {
                    backZ += position.Z;
                    backCount++;
                }
            }
        }
        Assert.True(faceCount > 0 && backCount > 0, "Both independent atlas patches must reach evaluated geometry.");
        var faceMeanZ = faceZ / faceCount;
        var backMeanZ = backZ / backCount;
        Assert.True(faceMeanZ > 0 && backMeanZ < 0, "The original face and back must remain on their observed world-Z sides.");
        var measuredFacing = new Vector3(0, 0, Math.Sign(faceMeanZ - backMeanZ));
        var axes = Assert.IsType<(Vector3 Facing, Vector3 Up)>(ModelSourceFacing.Resolve(scene));
        Assert.Equal(measuredFacing, axes.Facing);
        var bounds = new Bounds3(minimum, maximum);
        var frames = new[] { NativeModelPreviewAdmission.Frame(scene, bounds, 1).CreateFrame(1, 1),
            ModelPortraitFraming.CreateFullModel(scene, bounds, 1),
            CaptureCameraPolicy.Framed(scene, bounds, isLevel: false, 1) };
        Assert.Equal(frames[0].ViewProjection, frames[2].ViewProjection);
        foreach (var frame in frames)
        {
            Assert.True(Vector3.Dot(frame.Pose.Position - bounds.Center, measuredFacing) > 0,
                "The camera eye must lie on the facial side established by the original atlas surfaces.");
        }
        Assert.True(Project(frames[0], bounds.Center + measuredFacing).X < Project(frames[0], bounds.Center).X,
            "The independently measured facial direction must project left in the fresh viewer.");
        Assert.True(Project(frames[1], bounds.Center + measuredFacing).X > Project(frames[1], bounds.Center).X,
            "The independently measured facial direction must remain right-facing in the thumbnail.");
    }

    /// <summary>Rejects changed private fixture bytes before decoding without buffering another complete source.</summary>
    private static void AssertOriginalFixture(string path)
    {
        using var original = File.OpenRead(path);
        Assert.InRange(original.Length, 1, 64 * 1024);
        Assert.Equal(OriginalDigest, Convert.ToHexStringLower(SHA256.HashData(original)));
    }

    /// <summary>Creates immutable source evidence without a parser, filename rule, native renderer or copied game bytes.</summary>
    private static ModelDocument Source(string format, string path, string? digest, SceneSourceBasis? basis = null) =>
        new(format, path, [new SceneDefinition("main", [0])], [new SceneNode("original", Matrix4x4.Identity)], [],
            sourceIdentity: path, sourceBasis: basis ?? new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, normalizedByReader: true))
        { SourceProvenance = digest is null ? null : new SceneSourceProvenance(path, digest) };

    /// <summary>Uses the existing compositor's real placement ranges and wrapper nodes, then adds the existing application binding marker.</summary>
    private static ModelDocument Composed(ModelDocument body, ModelDocument outfit, Matrix4x4? placement = null)
    {
        var result = ModelSceneComposer.Compose("actor", [new ModelScenePlacement("base", body, placement ?? Matrix4x4.Identity),
            new ModelScenePlacement("outfit", outfit, Matrix4x4.Identity)], SceneUnits.Unknown, body.SourceBasis,
            "explicit-choice", TestContext.Current.CancellationToken).Document;
        var extras = JsonNode.Parse(result.ExtrasJson!)!.AsObject();
        extras["aweBfbbOutfitBinding"] = new JsonObject
        {
            ["version"] = 1,
            ["selectionIdentity"] = "explicit-choice",
            ["baseSource"] = body.SourceIdentity,
            ["outfitSource"] = outfit.SourceIdentity,
            ["policy"] = "ascii-authored-name-map-source-inverse-times-base-world"
        };
        return Copy(result, extras.ToJsonString(), "awt.bfbb.appearance");
    }

    /// <summary>Changes only display metadata while retaining the compositor's actual immutable arrays and source axes.</summary>
    private static ModelDocument Copy(ModelDocument source, string extras, string format, string? sourceIdentity = null) =>
        new(format, source.Name, source.Scenes, source.Nodes, source.Meshes, source.Materials, source.Images,
            source.Samplers, source.Animations, source.DefaultSceneIndex, sourceIdentity ?? source.SourceIdentity, extras, source.Skins,
            source.Diagnostics, source.Units, source.SourceBasis, source.NativeStates, source.LayerSets, source.Palettes, source.Cameras);

    /// <summary>Performs homogeneous projection for an independent screen-facing witness in either camera projection.</summary>
    private static Vector3 Project(CameraFrame frame, Vector3 point)
    {
        var clip = Vector4.Transform(new Vector4(point, 1), frame.ViewProjection);
        return new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
    }
}
