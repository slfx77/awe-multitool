// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks material, texture and visibility animation at AWE's production GLB preview boundary.</summary>
public sealed class NativeGlbPropertyAnimationTests
{
    private static readonly Vector4 Rest = new(.2f, .4f, .6f, .8f);
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");

    /// <summary>Direct and file-backed previews preserve original exports while sharing native property playback and rest restoration.</summary>
    /// <param name="fromFile">Whether to exercise the production file-selection builder rather than its direct-byte preparation entry point.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedPropertyGlbReachesNativePreviewAndThumbnailAdmission(bool fromFile)
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("awe-property-preview-").FullName;
        try
        {
            var path = Path.Combine(directory, "animated.glb");
            var writer = new ModelGlbWriter();
            var environment = await writer.PreflightAsync(new Dictionary<string, string>(), token);
            var plan = Assert.IsType<ModelGlbPlan>(writer.Plan(Source(), environment, new(), token));
            Assert.True(plan.IsSupported, string.Join("; ", plan.Limitations));
            Assert.Equal(ModelItemOutcome.Converted, (await writer.WriteAsync(new(plan, path), token)).Outcome);
            var bytes = await File.ReadAllBytesAsync(path, token);
            var prepared = fromFile
                ? ModelPreviewBuilder.Prepare(new(ModelSource.Glb, path, "animated"), cancellationToken: token)
                : ModelPreviewPreparation.FromGlb(bytes, "animated", "fixture:property-preview", token);

            Assert.Null(prepared.NativeUnsupportedReason);
            Assert.Null(prepared.Document);
            Assert.True(prepared.HasContent);
            Assert.Equal(1, prepared.Triangles);
            Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
            Assert.Equal(bytes, prepared.GetGlb(token).Glb);
            Assert.Equal(bytes, prepared.GetExportGlb(token).Glb);
            var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
            Assert.Equal(fromFile ? path : "fixture:property-preview", scene.SourceIdentity);
            var clip = Assert.Single(scene.Animations);
            Assert.Equal("appearance", clip.Name);
            Assert.Equal(2f, clip.DurationSeconds);
            Assert.Equal(5, clip.PropertyTracks.Count);
            Assert.True(NativeGlbAdmission.TryAdmit(scene, 0, false, out var reason, token), reason);
            Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnail, out var sceneIndex, out reason, token), reason);
            Assert.Same(scene, thumbnail);
            Assert.Equal(0, sceneIndex);

            var material = scene.Materials[0];
            var layer = Assert.Single(material.Layers);
            Assert.Equal(SceneTextureLayerRole.BaseColor, layer.Role);
            Assert.Equal(SceneAlphaMode.Mask, material.AlphaMode);
            Assert.True(material.DoubleSided);
            var evaluator = new ScenePoseEvaluator(scene, token);
            var pose = evaluator.CreateWorkspace(0, token);
            foreach (var time in new float[] { .25f, .5f, 1.25f, 1.5f, 1.75f, .25f })
            {
                evaluator.EvaluateClip(pose, 0, time, token);
                var color = pose.GetMaterial(0).BaseColor;
                Close(.2 + .3 * time, color.X);
                Close(.4 - .1 * time, color.Y);
                Close(.6 - .1 * time, color.Z);
                Close(.5 + .25 * time, color.W);
                var transform = pose.GetTextureLayerTransform(0, 0);
                Close(-.5 + .5 * time, transform.Offset.X);
                Close(.125, transform.Offset.Y);
                Assert.Equal(new Vector2(2, 3), transform.Scale);
                Close(.25, transform.Rotation);
                Assert.Equal(time < .5f || time >= 1.5f, pose.IsNodeVisible(0));
            }
            evaluator.EvaluateRest(pose, token);
            Assert.Equal(Rest, pose.GetMaterial(0).BaseColor);
            Assert.Equal(new Vector2(.25f, .125f), pose.GetTextureLayerTransform(0, 0).Offset);
            Assert.True(pose.IsNodeVisible(0));
            Assert.Same(scene, prepared.SharedScene);
            Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    /// <summary>Creates independent color, opacity, UV and visibility curves on one textured native-compatible surface.</summary>
    private static ModelDocument Source()
    {
        var multiply = new SceneBlendEquation(new(Vector4.Zero, Vector4.One, SceneBlendInput.DestinationColor),
            SceneBlendTerm.Zero, clamp: false);
        var binding = new SceneTextureBinding(0, 0) { Transform = new(new(.25f, .125f), new(2, 3), .25f) };
        var layer = new SceneTextureLayer(SceneTextureLayerRole.BaseColor, binding, SceneTextureSwizzle.Identity,
            multiply, multiply, Vector4.One, Vector4.One);
        var material = SceneMaterial.FromSource("surface", new(Rest, true, SceneLightingModel.Lambert, [layer]),
            new(new SceneBlendState(new(SceneBlendTerm.One, SceneBlendTerm.Zero), new(SceneBlendTerm.One, SceneBlendTerm.Zero), false),
                new SceneAlphaTest(SceneCompareFunction.GreaterEqual, .375), cull: SceneCullMode.None));
        var primitive = new ScenePrimitive("triangle",
            [new(new(-1, -1, 0), Vector3.UnitZ, Vector4.One, Vector2.Zero),
             new(new(1, -1, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitX),
             new(new(0, 1, 0), Vector3.UnitZ, Vector4.One, Vector2.UnitY)], [0, 1, 2], materialIndex: 0);
        var animation = new SceneAnimation("appearance", [], durationSeconds: 2, propertyTracks:
            [new(new(ScenePropertyKind.MaterialBaseColor, 0), new(3, [0, 2], [.2f, .4f, .6f, .8f, .2f, .4f])),
             new(new(ScenePropertyKind.MaterialAlpha, 0), new(1, [0, 2], [.5f, 1f])),
             new(new(ScenePropertyKind.LayerOffsetU, 0, 0), new(1, [0, 2], [-.5f, .5f])),
             new(new(ScenePropertyKind.NodeVisibility, 0), new(1, [0, .5f, 1.5f], [1f, 0f, 1f], SceneInterpolation.Step))]);
        return new("fixture", "property preview", [new("scene", [0])],
            [new SceneNode("triangle", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), meshIndex: 0)],
            [new("mesh", [primitive])], [material], [new("art", Png)],
            [new(SceneTextureWrap.Repeat, SceneTextureWrap.ClampToEdge)], [animation],
            units: new(1, SceneValueProvenance.Authored), sourceBasis: new(Vector3.UnitY, Vector3.UnitZ,
                SceneHandedness.RightHanded, provenance: SceneValueProvenance.Authored));
    }

    /// <summary>Checks an independently expected value with a small allowance for Float32 animation serialization.</summary>
    private static void Close(double expected, float actual) =>
        Assert.True(Math.Abs(expected - actual) < .000005, $"Expected {expected}, prepared {actual}.");
}
