// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks source-qualified display direction independently of labels, geometry conversion and native rendering.</summary>
public sealed class ModelSourceFacingTests
{
    private const string OriginalDigest = "27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65";
    private const string OtherDigest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    /// <summary>The original byte digest, not an SB-like filename, supplies a character-facing declaration.</summary>
    /// <param name="format">The existing physical or registered Granny 2 identifier.</param>
    [Theory]
    [InlineData("Granny2")]
    [InlineData("awt.gr2")]
    public void ExactConsumedSourceUsesDeclaredFrontDespiteFilename(string format)
    {
        var scene = Source(format, "completely-renamed.bin", OriginalDigest);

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
        }
        var changed = Copy(actor, extras.ToJsonString(), problem == "unrelated-format" ? "multitool.composition" : actor.SourceFormat);

        Assert.Null(ModelSourceFacing.Resolve(changed));
    }

    /// <summary>Both actual framing paths show the qualified front from the correct side and project it toward screen-right.</summary>
    /// <param name="perspective">Selects the viewer or full-model thumbnail projection.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothCameraProjectionsShowFrontFacingRight(bool perspective)
    {
        var scene = Source("Granny2", "actor.bin", OriginalDigest);
        var bounds = new Bounds3(new Vector3(-4, -2, -3), new Vector3(3, 6, 2));
        var frame = perspective ? NativeModelPreviewAdmission.Frame(scene, bounds, .75f).CreateFrame(.75f, 1)
            : ModelPortraitFraming.CreateFullModel(scene, bounds, .75f);
        var center = Project(frame, bounds.Center);
        var front = Project(frame, bounds.Center + Vector3.UnitZ);

        Assert.Equal(perspective, frame.Lens.IsPerspective);
        Assert.True(Vector3.Dot(frame.Pose.Position - bounds.Center, Vector3.UnitZ) > 0, "The eye must be on the measured facial side.");
        Assert.True(front.X > center.X, "The measured +Z front must point to screen-right.");
        Assert.True(front.Y < center.Y, "The original slight downward projection of the front is retained.");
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
            ["version"] = 1, ["selectionIdentity"] = "explicit-choice", ["baseSource"] = body.SourceIdentity,
            ["outfitSource"] = outfit.SourceIdentity, ["policy"] = "ascii-authored-name-map-source-inverse-times-base-world"
        };
        return Copy(result, extras.ToJsonString(), "awt.bfbb.appearance");
    }

    /// <summary>Changes only display metadata while retaining the compositor's actual immutable arrays and source axes.</summary>
    private static ModelDocument Copy(ModelDocument source, string extras, string format) =>
        new(format, source.Name, source.Scenes, source.Nodes, source.Meshes, source.Materials, source.Images,
            source.Samplers, source.Animations, source.DefaultSceneIndex, source.SourceIdentity, extras, source.Skins,
            source.Diagnostics, source.Units, source.SourceBasis, source.NativeStates, source.LayerSets, source.Palettes, source.Cameras);

    /// <summary>Performs homogeneous projection for an independent screen-facing witness in either camera projection.</summary>
    private static Vector3 Project(CameraFrame frame, Vector3 point)
    {
        var clip = Vector4.Transform(new Vector4(point, 1), frame.ViewProjection);
        return new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
    }
}
