// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises encoded DDS16 through AWE's registered ASE conversion and its actual GUI-job and CLI reporting routes.</summary>
/// <remarks>These tiny fixtures use deterministic capacity observations with the production memory gate and estimates.
/// They establish encoded conversion and fidelity reporting,
/// not Viewer-profile export, native GPU rendering or visual parity.</remarks>
public sealed class AseRgba16DdsConversionTests
{
    /// <summary>The GUI conversion job publishes exact PNG16 words, reports omitted mips, and retains caller source ownership.</summary>
    /// <returns>Completion after the shared conversion, report and all source streams have retired.</returns>
    [Fact]
    public async Task SourceConversionJobPreservesBoundRgba16PixelsAndOriginalInputs()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var fixture = await AseRgba16DdsConversionFixture.CreateAsync(Path.Combine(directory.Root, "source"), 11, token);
        await using var source = await ModelFileSource.OpenAsync(fixture.ModelPath, fixture.Root, token);
        var output = Path.Combine(directory.Root, "export", "selected.glb");
        using var report = new MemoryStream();
        var request = ModelWorkflow.CreateConversionRequest([source.Input], output, new ModelConvertOptions(), 1,
            null, null, null, report, token);
        ModelConvertResult? completed = null;

        var written = await new ModelExportJobOperation(conversion: ModelWorkflowTestMemory.CreateConversionOperation()).ExecuteAsync(
            new ModelExportJobRequest(request, result => completed = result), token);

        var result = Assert.IsType<ModelConvertResult>(completed);
        var item = Assert.Single(result.Items);
        Assert.True(item.Outcome == ModelItemOutcome.Converted, item.Reason);
        Assert.True(written);
        Assert.Equal(0, result.ExitCode);
        Assert.Same(source.Input, item.Item.Input);
        Assert.Equal(output, item.Item.OutputPath);
        Assert.Equal(new FileInfo(output).Length, item.BytesWritten);
        Assert.Null(result.ReportFailure);
        Assert.Null(item.CleanupFailure);
        Assert.Null(item.UnretiredInput);
        Assert.Null(item.UnretiredCache);
        Assert.Equal(0, item.Fidelity!.Pending);
        Assert.True(item.Fidelity.Count(ModelFidelityOutcome.Degraded) > 0);
        Assert.True(report.CanWrite);
        using var json = JsonDocument.Parse(report.ToArray());
        AssertSuccessfulFidelity(Assert.Single(json.RootElement.GetProperty("items").EnumerateArray()));
        AssertBoundPng16(await File.ReadAllBytesAsync(output, token));
        await fixture.AssertUnchangedAsync(token);
        await using var reopened = await source.Source.OpenReadAsync(source.Input.Source.Reference, token);
        var original = new byte[fixture.ModelBytes.Length];
        await reopened.ReadExactlyAsync(original, token);
        Assert.Equal(fixture.ModelBytes, original);
    }

    /// <summary>The actual command keeps JSON-only stdout and established exits for exact UNORM conversion and float refusal.</summary>
    /// <param name="format">The independently authored DXGI identity.</param><param name="exitCode">The established CLI result.</param>
    /// <returns>Completion after the command and its borrowed report stream finish.</returns>
    [Theory]
    [InlineData(11, 0)]
    [InlineData(10, 1)]
    public async Task CommandPreservesJsonFidelityAndUnsupportedFormatExit(int format, int exitCode)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var fixture = await AseRgba16DdsConversionFixture.CreateAsync(Path.Combine(directory.Root, "source"), format, token);
        var output = Path.Combine(directory.Root, "export", "chosen.glb");
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new MemoryStream();

        var actualExit = await ModelConvertCommand.ExecuteAsync(fixture.ModelPath, output, "glb", 1, false, 1,
            text, error, null, null, fixture.Root, null, json, false, ModelWorkflowTestMemory.CreateGate(), token);

        Assert.Equal(exitCode, actualExit);
        Assert.Empty(text.ToString());
        Assert.Empty(error.ToString());
        Assert.True(json.CanWrite);
        using var document = JsonDocument.Parse(json.ToArray());
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal(actualExit, root.GetProperty("exitCode").GetInt32());
        Assert.Equal(output, root.GetProperty("outputPath").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("requestedReportPath").ValueKind);
        var item = Assert.Single(root.GetProperty("items").EnumerateArray());
        Assert.Equal(Path.GetFileName(fixture.ModelPath), item.GetProperty("source").GetProperty("path").GetString());
        Assert.Equal(fixture.ModelPath, item.GetProperty("physicalInputPath").GetString());
        Assert.Equal(output, item.GetProperty("outputPath").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("cleanupFailure").ValueKind);
        if (format == 11)
        {
            Assert.Equal("Converted", item.GetProperty("outcome").GetString());
            Assert.Equal(new FileInfo(output).Length, item.GetProperty("bytesWritten").GetInt64());
            AssertSuccessfulFidelity(item);
            AssertBoundPng16(await File.ReadAllBytesAsync(output, token));
        }
        else
        {
            Assert.Equal("Unsupported", item.GetProperty("outcome").GetString());
            Assert.Equal(0, item.GetProperty("bytesWritten").GetInt64());
            Assert.False(File.Exists(output));
            var row = Assert.Single(item.GetProperty("fidelity").GetProperty("rows").EnumerateArray(),
                candidate => candidate.GetProperty("reasonCode").GetString() == "image.unsupported");
            Assert.Equal("Image", row.GetProperty("target").GetProperty("kind").GetString());
            Assert.Equal("Degraded", row.GetProperty("outcome").GetString());
            Assert.Equal(JsonValueKind.Null, row.GetProperty("bounds").ValueKind);
        }
        await fixture.AssertUnchangedAsync(token);
    }

    /// <summary>Checks the writer's resolved full rows rather than treating a successful exit as lossless export.</summary>
    /// <param name="item">One actual Shared JSON report item.</param>
    private static void AssertSuccessfulFidelity(JsonElement item)
    {
        var fidelity = item.GetProperty("fidelity");
        Assert.Equal(0, fidelity.GetProperty("pending").GetInt32());
        var rows = fidelity.GetProperty("rows").EnumerateArray().ToArray();
        var pixels = Assert.Single(rows, row => row.GetProperty("reasonCode").GetString() == "image.level-zero-png");
        Assert.Equal("Image", pixels.GetProperty("target").GetProperty("kind").GetString());
        Assert.Equal("pixels", pixels.GetProperty("featureId").GetString());
        Assert.Equal("Converted", pixels.GetProperty("outcome").GetString());
        var mips = Assert.Single(rows, row => row.GetProperty("reasonCode").GetString() == "image.lower-mips-omitted");
        Assert.Equal(pixels.GetProperty("target").GetRawText(), mips.GetProperty("target").GetRawText());
        Assert.Equal("mips", mips.GetProperty("featureId").GetString());
        Assert.Equal("Degraded", mips.GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, mips.GetProperty("bounds").ValueKind);
    }

    /// <summary>Follows the emitted primitive's actual material and texture binding before independently decoding every PNG16 sample.</summary>
    /// <param name="glb">The bytes committed by the real registered Shared writer.</param>
    private static void AssertBoundPng16(byte[] glb)
    {
        Assert.Equal(0x46546c67u, BinaryPrimitives.ReadUInt32LittleEndian(glb));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(4)));
        Assert.Equal(glb.Length, BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(8)));
        var jsonLength = BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(12));
        using var document = JsonDocument.Parse(glb.AsMemory(20, jsonLength));
        var root = document.RootElement;
        var primitive = Assert.Single(Assert.Single(root.GetProperty("meshes").EnumerateArray())
            .GetProperty("primitives").EnumerateArray());
        var material = root.GetProperty("materials")[primitive.GetProperty("material").GetInt32()];
        Assert.Equal("surface", material.GetProperty("name").GetString());
        var textureIndex = material.GetProperty("pbrMetallicRoughness").GetProperty("baseColorTexture")
            .GetProperty("index").GetInt32();
        var texture = root.GetProperty("textures")[textureIndex];
        Assert.False(texture.TryGetProperty("extensions", out var extensions) && extensions.TryGetProperty("MSFT_texture_dds", out _));
        var image = root.GetProperty("images")[texture.GetProperty("source").GetInt32()];
        Assert.Equal("image/png", image.GetProperty("mimeType").GetString());
        Assert.Single(root.GetProperty("images").EnumerateArray());
        var view = root.GetProperty("bufferViews")[image.GetProperty("bufferView").GetInt32()];
        var offset = view.TryGetProperty("byteOffset", out var start) ? start.GetInt32() : 0;
        var png = glb.AsSpan(28 + jsonLength + offset, view.GetProperty("byteLength").GetInt32()).ToArray();
        Assert.Equal(16, png[24]);
        using var decoded = Image.Load<Rgba64>(png);
        Assert.Equal((4, 4), (decoded.Width, decoded.Height));
        var pixels = new Rgba64[16];
        decoded.CopyPixelDataTo(pixels);
        Assert.Equal(NativeGlbRgba16DdsFixture.BasePixels, pixels);
    }
}
