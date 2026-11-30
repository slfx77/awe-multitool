// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks animated transmission texture transforms through AWE's actual preparation, native admission and original-byte export.</summary>
public sealed class NativeGlbTransmissionAnimationTests
{
    private const string Transmission = "KHR_materials_transmission";
    private const string Transform = "KHR_texture_transform";
    private const string Pointer = "KHR_animation_pointer";

    /// <summary>Preview and thumbnail routes preserve static transmission while animating only its exact texture occurrence.</summary>
    /// <param name="route">The direct-byte, Models file or thumbnail preparation entry point.</param>
    /// <param name="factor">The authored static transmission amount, including an inactive map with retained animation.</param>
    [Theory]
    [InlineData("bytes", .625f)]
    [InlineData("file", .625f)]
    [InlineData("thumbnail", .625f)]
    [InlineData("bytes", 0f)]
    public async Task PreparationAndThumbnailAdmissionRetainTransmissionTextureAnimation(string route, float factor)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "animated transmission.glb");
        var token = TestContext.Current.CancellationToken;
        var bytes = Fixture(factor);
        await File.WriteAllBytesAsync(path, bytes, token);
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "animated transmission");
        var prepared = route switch
        {
            "bytes" => ModelPreviewPreparation.FromGlb(bytes, "animated transmission", path, token),
            "file" => ModelPreviewBuilder.Prepare(request, cancellationToken: token),
            "thumbnail" => ModelPreviewBuilder.PrepareThumbnail(request, null, token).Model,
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.True(prepared.HasContent);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        AssertTransmissionAnimation(scene, factor, token);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        Assert.Null(reason);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnail, out var sceneIndex, out reason, token), reason);
        Assert.Null(reason);
        Assert.Same(scene, thumbnail);
        Assert.Equal(scene.DefaultSceneIndex, sceneIndex);
        Assert.Same(scene, prepared.SharedScene);
        Assert.Equal(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>A selected native preparation exports the exact original transmitting animation after its source file changes.</summary>
    [Fact]
    public async Task SelectedExportUsesRetainedBytesAfterSourceReplacement()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(directory.Root, "selected.glb");
        var bytes = Fixture(.625f);
        await File.WriteAllBytesAsync(path, bytes, token);
        var prepared = ModelPreviewBuilder.Prepare(new(ModelSource.Glb, path, "selected transmission"), cancellationToken: token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        AssertTransmissionAnimation(scene, .625f, token);
        await File.WriteAllTextAsync(path, "source replaced after preview", token);

        var output = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared,
            Path.Combine(directory.Root, "export"), "selected"), token);
        var exported = await File.ReadAllBytesAsync(output.OutputPath!, token);
        Assert.Equal(1, output.Triangles);
        Assert.Equal(bytes, exported);
        Assert.Same(scene, prepared.SharedScene);
        var reopened = ModelPreviewPreparation.FromGlb(exported, "reopened transmission", output.OutputPath, token);
        Assert.Null(reopened.NativeUnsupportedReason);
        AssertTransmissionAnimation(Assert.IsType<ModelDocument>(reopened.SharedScene), .625f, token);
    }

    /// <summary>Checks imported factors and source layers against independently authored UV and node animation samples.</summary>
    /// <param name="scene">The exact shared scene retained by the AWE production preparation.</param>
    /// <param name="factor">The expected static factor, independent of alpha and animation.</param>
    /// <param name="token">Cancellation for native pose evaluation.</param>
    private static void AssertTransmissionAnimation(ModelDocument scene, float factor, CancellationToken token)
    {
        Assert.Equal(0, Assert.Single(Assert.Single(scene.Meshes).Primitives).MaterialIndex);
        var material = scene.Materials[0];
        Assert.False(material.Unlit);
        Assert.Equal(.375f, material.BaseColor.W);
        Assert.Equal(factor, material.TransmissionFactor);
        Assert.Equal(factor, material.Source!.TransmissionFactor);
        var binding = Assert.IsType<SceneTextureBinding>(material.TransmissionTexture);
        Assert.Equal(0, binding.ImageIndex);
        Assert.Equal(0, binding.SamplerIndex);
        Assert.Equal(0, binding.TextureCoordinateSet);
        Assert.Equal(1, binding.EffectiveTextureCoordinateSet);
        Assert.Equal(new SceneTextureTransform(new(.25f, .5f), new(2, -1), .125f)
        { TextureCoordinateOverride = 1 }, binding.Transform);
        Assert.Equal(material.Texture, material.TransmissionTexture);
        var layers = material.Layers.Select((layer, index) => (layer, index)).ToArray();
        var transmissionLayer = Assert.Single(layers, item => item.layer.Role == SceneTextureLayerRole.Transmission);
        var baseLayer = Assert.Single(layers, item => item.layer.Role == SceneTextureLayerRole.BaseColor);
        Assert.NotEqual(baseLayer.index, transmissionLayer.index);
        Assert.Equal(binding, transmissionLayer.layer.Binding);
        var clip = Assert.Single(scene.Animations);
        Assert.Equal(2f, clip.DurationSeconds);
        Assert.Single(clip.TransformTracks);
        Assert.Equal(3, clip.PropertyTracks.Count);
        Assert.All(clip.PropertyTracks, track =>
        {
            Assert.Equal(0, track.Target.Index);
            Assert.Equal(transmissionLayer.index, track.Target.LayerIndex);
        });
        Assert.Equal(new[] { ScenePropertyKind.LayerOffsetU, ScenePropertyKind.LayerOffsetV, ScenePropertyKind.LayerRotation },
            clip.PropertyTracks.Select(track => track.Target.Kind).OrderBy(kind => kind));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, token);
        foreach (var time in new[] { 0f, .5f, 1f, 1.75f, .25f })
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var animated = pose.GetTextureLayerTransform(0, transmissionLayer.index);
            Assert.Equal(-.5f + .5f * time, animated.Offset.X, 5);
            Assert.Equal(.125f + .25f * time, animated.Offset.Y, 5);
            Assert.Equal(.125f + .25f * time, animated.Rotation, 5);
            Assert.Equal(new Vector2(2, -1), animated.Scale);
            Assert.Equal(binding.Transform, pose.GetTextureLayerTransform(0, baseLayer.index));
            Assert.Equal(factor, material.TransmissionFactor);
            Assert.Equal(.375f, pose.GetMaterial(0).BaseColor.W);
            Assert.Equal(time, pose.WorldMatrices.Span[0].M41, 5);
        }
        evaluator.EvaluateRest(pose, token);
        Assert.Equal(binding.Transform, pose.GetTextureLayerTransform(0, transmissionLayer.index));
        Assert.Equal(binding.Transform, pose.GetTextureLayerTransform(0, baseLayer.index));
        SceneValidation.ValidateStructure(scene, token);
    }

    /// <summary>Adds independently authored transmission and animation-pointer data to the existing original-JSON triangle fixture.</summary>
    /// <param name="factor">The exact static factor recorded in the transmitting material extension.</param>
    /// <returns>An aligned self-contained GLB; no production writer generates the importer oracle.</returns>
    private static byte[] Fixture(float factor)
    {
        var original = NativeGlbNormalMappingTests.NormalMappedGlb();
        var jsonLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(12)));
        var json = JsonNode.Parse(Encoding.UTF8.GetString(original, 20, jsonLength))!.AsObject();
        var binaryOffset = 20 + jsonLength;
        var binaryLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(binaryOffset)));
        using var payload = new MemoryStream();
        payload.Write(original.AsSpan(binaryOffset + 8, binaryLength));
        using var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true);
        var views = json["bufferViews"]!.AsArray();
        var accessors = json["accessors"]!.AsArray();
        var offsets = AddFloats(writer, views, accessors, [-.5f, .125f, .5f, .625f], "VEC2", 2);
        var rotations = AddFloats(writer, views, accessors, [.125f, .625f], "SCALAR", 2);
        json["buffers"]![0]!["byteLength"] = payload.Length;
        json["extensionsUsed"] = new JsonArray(Transmission, Transform, Pointer);
        json["extensionsRequired"] = new JsonArray(Transmission, Transform, Pointer);
        var material = json["materials"]![0]!.AsObject();
        material.Remove("normalTexture");
        material["pbrMetallicRoughness"]!["baseColorFactor"] = new JsonArray(.6f, .6f, .6f, .375f);
        var binding = new JsonObject
        {
            ["index"] = 0,
            ["texCoord"] = 0,
            ["extensions"] = new JsonObject
            {
                [Transform] = new JsonObject
                {
                    ["offset"] = new JsonArray(.25f, .5f),
                    ["scale"] = new JsonArray(2f, -1f),
                    ["rotation"] = .125f,
                    ["texCoord"] = 1
                }
            }
        };
        material["pbrMetallicRoughness"]!["baseColorTexture"] = binding.DeepClone();
        material["extensions"] = new JsonObject
        {
            [Transmission] = new JsonObject { ["transmissionFactor"] = factor, ["transmissionTexture"] = binding }
        };
        var animation = json["animations"]![0]!.AsObject();
        var samplers = animation["samplers"]!.AsArray();
        var channels = animation["channels"]!.AsArray();
        AddChannel(samplers, channels, offsets, "offset");
        AddChannel(samplers, channels, rotations, "rotation");
        var encoded = Encoding.UTF8.GetBytes(json.ToJsonString());
        var alignedJson = (encoded.Length + 3) & ~3;
        var binary = payload.ToArray();
        using var glb = new MemoryStream();
        using var output = new BinaryWriter(glb, Encoding.UTF8, leaveOpen: true);
        output.Write(0x46546C67u); output.Write(2u); output.Write(28 + alignedJson + binary.Length);
        output.Write(alignedJson); output.Write(0x4E4F534Au); output.Write(encoded);
        while (glb.Position % 4 != 0) output.Write((byte)0x20);
        output.Write(binary.Length); output.Write(0x004E4942u); output.Write(binary);
        return glb.ToArray();
    }

    /// <summary>Appends a bounded aligned float accessor without changing existing geometry or image buffer views.</summary>
    /// <param name="writer">The owned fixture payload writer.</param>
    /// <param name="views">The original and appended buffer views.</param>
    /// <param name="accessors">The original and appended typed accessors.</param>
    /// <param name="values">Exact authored animation output values.</param>
    /// <param name="type">The scalar or vector accessor shape.</param>
    /// <param name="count">The number of authored keys.</param>
    /// <returns>The appended accessor index used by one animation sampler.</returns>
    private static int AddFloats(BinaryWriter writer, JsonArray views, JsonArray accessors,
        float[] values, string type, int count)
    {
        var offset = writer.BaseStream.Position;
        foreach (var value in values) writer.Write(value);
        var index = accessors.Count;
        accessors.Add(new JsonObject { ["bufferView"] = views.Count, ["componentType"] = 5126, ["count"] = count, ["type"] = type });
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = values.Length * 4 });
        return index;
    }

    /// <summary>Targets one exact transmission texture-transform member with the existing two-second source clock.</summary>
    /// <param name="samplers">The containing animation's sampler array.</param>
    /// <param name="channels">The containing animation's channel array.</param>
    /// <param name="output">The accessor holding authored output values.</param>
    /// <param name="member">The selected offset or rotation transform member.</param>
    private static void AddChannel(JsonArray samplers, JsonArray channels, int output, string member)
    {
        var sampler = samplers.Count;
        samplers.Add(new JsonObject { ["input"] = 4, ["output"] = output, ["interpolation"] = "LINEAR" });
        channels.Add(new JsonObject
        {
            ["sampler"] = sampler,
            ["target"] = new JsonObject
            {
                ["path"] = "pointer",
                ["extensions"] = new JsonObject
                {
                    [Pointer] = new JsonObject
                    {
                        ["pointer"] = $"/materials/0/extensions/{Transmission}/transmissionTexture/extensions/{Transform}/{member}"
                    }
                }
            }
        });
    }
}
