// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises production conversion and packaging of sequential cabinet models with exact record ownership.</summary>
public sealed class OmtCabinetModelExportTests
{
    private static readonly string[] ExpectedDuplicatePaths =
        ["models/repeated.entry-00000000.omt", "models/repeated.entry-00000001.omt", "models/repeated.entry-00000002.omt"];
    /// <summary>Duplicate original names produce distinct GLBs, and an invalid middle record does not discard either success.</summary>
    /// <returns>Completion after independently reading exported geometry and pixels and reopening all original records.</returns>
    [Fact]
    public async Task DuplicateCabinetModelsConvertAroundMalformedRecord()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        using var output = new ModelExportTestDirectory();
        var changed = (byte[])canvas.Payload.Clone();
        changed[^1] ^= 0x40;
        var malformed = OmtNativePreviewAdmissionTests.Container(canvas.Payload);
        BinaryPrimitives.WriteInt32BigEndian(malformed.AsSpan(4), int.MaxValue);
        byte[][] payloads = [OmtNativePreviewAdmissionTests.Container(canvas.Payload), malformed,
            OmtNativePreviewAdmissionTests.Container(changed)];
        const string originalPath = "models/repeated.omt";
        using var cabinet = new CabinetFixture((originalPath, payloads[0], false),
            (originalPath, payloads[1], true), (originalPath, payloads[2], true));
        await using var source = new InstallShieldAssetSource(cabinet.Header);
        var inputs = await InputsAsync(source, token);
        Assert.All(source.Catalog, entry => Assert.Equal(originalPath, entry.OriginalPath));
        Assert.NotEqual(inputs[0].Source.Reference, inputs[2].Source.Reference);
        Assert.NotEqual(inputs[0].RelativePath, inputs[2].RelativePath);
        Assert.Equal(ExpectedDuplicatePaths, inputs.Select(input => input.RelativePath));
        var request = ModelWorkflow.CreateConversionRequest(inputs, output.Root, new ModelConvertOptions("glb", 2),
            .01, omtShapeOrdinal: 1, cancellationToken: token);

        var result = await ModelWorkflow.ConvertAsync(request, ModelWorkflowTestMemory.CreateGate(), token);
        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.True(result.Plan.CanExecute);
        Assert.Equal(1, result.ExitCode);
        Assert.False(result.MemoryStopped);
        Assert.False(result.Canceled);
        Assert.Collection(result.Items,
            item => Assert.True(item.Outcome == ModelItemOutcome.Converted, item.Reason),
            item => Assert.True(item.Outcome == ModelItemOutcome.Failed, item.Reason),
            item => Assert.True(item.Outcome == ModelItemOutcome.Converted, item.Reason));
        Assert.NotEmpty(result.Items[1].Reason!);
        Assert.False(File.Exists(result.Items[1].Item.OutputPath));
        for (var index = 0; index < inputs.Count; index++)
        {
            var item = result.Items[index];
            Assert.Same(inputs[index], item.Item.Input);
            Assert.Equal(source.Catalog[index].ExportPath, item.Item.Input.RelativePath);
            Assert.Equal(Path.Combine(output.Root, "data1",
                (source.Catalog[index].ExportPath + ".glb").Replace('/', Path.DirectorySeparatorChar)), item.Item.OutputPath);
            Assert.Null(item.UnretiredInput);
            Assert.Null(item.UnretiredCache);
            Assert.Null(item.CleanupFailure);
            if (index != 1)
            {
                Assert.Equal(new FileInfo(item.Item.OutputPath!).Length, item.BytesWritten);
                Assert.Equal(18, item.Coverage!.Total);
                Assert.True(item.Memory!.Estimate.RequiredAvailableBytes >= ModelMemoryEstimate.MinimumAvailableBytes);
                AssertGlb(item.Item.OutputPath!, index == 2);
            }
            await AssertSourceStillReadableAsync(source, inputs[index], payloads[index], token);
        }
        Assert.Equal(2, Directory.GetFiles(output.Root, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Both cabinet storage kinds produce packages retaining shape identity, original geometry, material links and decoded art.</summary>
    /// <param name="selected">The uncompressed first or compressed second duplicate record.</param>
    /// <returns>Completion after reading the manifest and referenced binary/image entries without launching Blender.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DuplicateCabinetRecordPackagesItsOwnGeometryAndArtwork(int selected)
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        using var output = new ModelExportTestDirectory();
        var changed = (byte[])canvas.Payload.Clone();
        changed[^1] ^= 0x40;
        byte[][] payloads = [OmtNativePreviewAdmissionTests.Container(canvas.Payload),
            OmtNativePreviewAdmissionTests.Container(changed)];
        using var cabinet = new CabinetFixture(("models/repeated.omt", payloads[0], false),
            ("models/repeated.omt", payloads[1], true));
        await using var source = new InstallShieldAssetSource(cabinet.Header);
        var input = (await InputsAsync(source, token))[selected];
        var destination = Path.Combine(output.Root, "selected.zip");
        var request = ModelWorkflow.CreatePackageRequest(input, destination, new ModelConvertOptions("blend", 2),
            .01, omtShapeOrdinal: 1, cancellationToken: token);

        var result = await ModelWorkflow.PackageAsync(request, ModelWorkflowTestMemory.CreateGate(), token);
        await ModelWorkflow.RetireReturnedResourcesAsync(result);

        Assert.True(result.Outcome == ModelItemOutcome.Converted, result.Reason);
        Assert.Equal(0, result.ExitCode);
        Assert.Same(input, result.Input);
        Assert.Equal(input.Source.Reference, result.Coverage!.Source);
        Assert.Equal(18, result.Coverage.TotalCount);
        Assert.NotNull(result.PlannedFidelity);
        Assert.True(result.MemoryUsage!.Estimate.RequiredAvailableBytes >= ModelMemoryEstimate.MinimumAvailableBytes);
        Assert.Equal(new FileInfo(destination).Length, result.BytesWritten);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
        using var archive = await ZipFile.OpenReadAsync(destination, token);
        using var manifest = JsonDocument.Parse(await EntryBytesAsync(archive, "manifest.json", token));
        var root = manifest.RootElement;
        Assert.Equal("awt.omt", root.GetProperty("sourceFormat").GetString());
        Assert.Equal($"{input.Source.Reference}/omt-shape:1", root.GetProperty("sourceIdentity").GetString());
        Assert.Equal(.01, root.GetProperty("units").GetProperty("metersPerUnit").GetDouble());
        Assert.Equal(.02, root.GetProperty("root").GetProperty("scale").GetDouble());
        var mesh = Assert.Single(root.GetProperty("meshes").EnumerateArray());
        var primitive = Assert.Single(mesh.GetProperty("primitives").EnumerateArray());
        Assert.Equal(3, primitive.GetProperty("vertexCount").GetInt32());
        Assert.Equal(1, primitive.GetProperty("triangleCount").GetInt32());
        Assert.Equal(0, primitive.GetProperty("material").GetInt32());
        var position = primitive.GetProperty("position");
        Assert.Equal("Float32", position.GetProperty("componentType").GetString());
        Assert.Equal(3, position.GetProperty("components").GetInt32());
        Assert.Equal(3, position.GetProperty("count").GetInt32());
        var geometry = await EntryBytesAsync(archive, position.GetProperty("path").GetString()!, token);
        Assert.Equal(36, geometry.Length);
        float[] expected = [1, 2, 6, 3, 2, 6, 1, 4, 6];
        for (var index = 0; index < expected.Length; index++)
            Assert.Equal(expected[index], BinaryPrimitives.ReadSingleLittleEndian(geometry.AsSpan(index * sizeof(float))));
        var indices = await EntryBytesAsync(archive,
            primitive.GetProperty("indices").GetProperty("path").GetString()!, token);
        Assert.Equal(12, indices.Length);
        for (var index = 0; index < 3; index++)
            Assert.Equal(index, BinaryPrimitives.ReadInt32LittleEndian(indices.AsSpan(index * sizeof(int))));
        var material = Assert.Single(root.GetProperty("materials").EnumerateArray());
        Assert.Equal(0, material.GetProperty("texture").GetProperty("image").GetInt32());
        Assert.Equal("Clockwise", material.GetProperty("renderState").GetProperty("frontFace").GetString());
        var image = Assert.Single(root.GetProperty("images").EnumerateArray());
        Assert.Equal("OmCv", image.GetProperty("originalContainer").GetString());
        var imageBytes = await EntryBytesAsync(archive, image.GetProperty("path").GetString()!, token);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(imageBytes)), image.GetProperty("sha256").GetString());
        AssertPixels(imageBytes, selected == 1);
        await AssertSourceStillReadableAsync(source, input, payloads[selected], token);
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output.Root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>Maps catalog-provided collision-safe paths while retaining original records and provenance as source identity.</summary>
    /// <param name="source">The caller-owned production cabinet source.</param>
    /// <param name="token">Cancels metadata enumeration.</param>
    /// <returns>One borrowed conversion mapping per original cabinet record in table order.</returns>
    private static async Task<List<ModelInputItem>> InputsAsync(InstallShieldAssetSource source, CancellationToken token)
    {
        var inputs = new List<ModelInputItem>();
        await foreach (var entry in source.EnumerateAsync(cancellationToken: token))
            inputs.Add(ModelInputItem.ContainerEntry(new ModelSourceItem(source, entry), source.HeaderPath,
                source.GetEntry(entry.Reference).ExportPath, explicitlyNamed: true));
        return inputs;
    }

    /// <summary>Reads the written GLB independently and checks source coordinates, applied units and the material's actual image binding.</summary>
    /// <param name="path">The committed GLB.</param>
    /// <param name="changed">Whether the second original record's last texel is expected.</param>
    private static void AssertGlb(string path, bool changed)
    {
        var model = SharpGLTF.Schema2.ModelRoot.Load(path);
        var primitive = Assert.Single(Assert.Single(model.LogicalMeshes).Primitives);
        var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
        Assert.Equal(new[] { new Vector3(1, 2, 6), new Vector3(3, 2, 6), new Vector3(1, 4, 6) }, positions);
        Assert.Equal(3, primitive.GetIndexAccessor().Count);
        var node = Assert.Single(model.LogicalNodes, value => value.Mesh is not null);
        Assert.True(Vector3.Distance(new Vector3(.02f, .04f, -.12f),
            Vector3.Transform(positions[0], node.WorldMatrix)) < 1e-6f);
        var material = Assert.Single(model.LogicalMaterials);
        Assert.Same(material, primitive.Material);
        var channel = material.FindChannel("BaseColor");
        Assert.True(channel.HasValue);
        Assert.NotNull(channel.Value.Texture);
        var image = Assert.Single(model.LogicalImages);
        Assert.Same(image, channel.Value.Texture.PrimaryImage);
        AssertPixels(image.Content.Content.Span, changed);
    }

    /// <summary>Checks independently authored color-key and RGB values, including the record-specific last texel.</summary>
    /// <param name="bytes">The exported PNG payload.</param>
    /// <param name="changed">Whether the second original record's modified blue component is expected.</param>
    private static void AssertPixels(ReadOnlySpan<byte> bytes, bool changed)
    {
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(bytes);
        Assert.Equal(3, pixels.Width);
        Assert.Equal(2, pixels.Height);
        Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
        Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        Assert.Equal(new Rgba32(0xdd, 0xee, changed ? (byte)0xbf : (byte)0xff, 255), pixels[2, 1]);
    }

    /// <summary>Reads one tiny fixture package entry without using the production importer or geometry deserializer.</summary>
    /// <param name="archive">The opened committed ZIP.</param>
    /// <param name="name">The entry name from the public manifest.</param>
    /// <param name="token">Cancels fixture reads.</param>
    /// <returns>The complete entry bytes after checking its declared length.</returns>
    private static async Task<byte[]> EntryBytesAsync(ZipArchive archive, string name, CancellationToken token)
    {
        var entry = archive.GetEntry(name);
        Assert.NotNull(entry);
        Assert.InRange(entry.Length, 1, 1024 * 1024);
        await using var stream = await entry.OpenAsync(token);
        var bytes = new byte[checked((int)entry.Length)];
        await stream.ReadExactlyAsync(bytes, token);
        Assert.Equal(-1, stream.ReadByte());
        return bytes;
    }

    /// <summary>Proves operation cleanup leaves the borrowed source usable and the exact original sequential record unchanged.</summary>
    /// <param name="source">The retained cabinet source.</param>
    /// <param name="input">The exact original record.</param>
    /// <param name="expected">The independently encoded container bytes.</param>
    /// <param name="token">Cancels source reopening and reading.</param>
    /// <returns>Completion after the new caller-owned cursor retires.</returns>
    private static async Task AssertSourceStillReadableAsync(InstallShieldAssetSource source, ModelInputItem input,
        byte[] expected, CancellationToken token)
    {
        await using var stream = await source.OpenReadAsync(input.Source.Reference, token);
        Assert.False(stream.CanSeek);
        var bytes = new byte[expected.Length];
        await stream.ReadExactlyAsync(bytes, token);
        Assert.Equal(expected, bytes);
        Assert.Equal(-1, stream.ReadByte());
    }
}
