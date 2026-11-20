// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises external animation admission through an ordinary loose-file conversion request.</summary>
public sealed class Gr2ConversionAdmissionTests
{
    private const long MiB = 1024L * 1024;

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ConversionUsesBoundedHeadersOnlyForExactRecognizedAnimation(bool recognized, bool sourceRelative)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var modelPath = Path.Combine(directory.Root, "body.bin");
        var animation = recognized ? Gr2RootPlacementFixture.Create() : new byte[16];
        var output = Path.Combine(directory.Root, "result.glb");
        await File.WriteAllBytesAsync(modelPath,
            GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity)), token);
        await File.WriteAllBytesAsync(Path.Combine(directory.Root, "walk.bin"), animation, token);
        await using var source = await ModelFileSource.OpenAsync(modelPath, directory.Root, token);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.AnimationSourceOption] = sourceRelative ? "./walk.bin" : "walk.bin"
        };
        var request = ModelWorkflow.CreateConversionRequest([source.Input], output, new ModelConvertOptions(),
            .01, null, options, token);
        var conservative = request.EstimateMemory(source.Input);

        var reduced = recognized && sourceRelative;
        var gate = new ModelMemoryGate(() => new ModelMemorySample((reduced ? 6L : 16L) * 1024 * MiB));
        var result = await ModelWorkflowTestMemory.CreateConversionOperation(gate).ExecuteAsync(request, token);

        var item = Assert.Single(result.Items);
        var memory = Assert.IsType<ModelMemoryUsage>(item.Memory);
        Assert.Null(item.CleanupFailure);
        Assert.Null(item.UnretiredInput);
        Assert.Null(item.UnretiredCache);
        if (reduced)
        {
            // The authored clip contains one 4096-byte uncompressed section plus its header and relocations.
            Assert.Equal(conservative.CompanionBytes - 4096 * MiB + 1024 * MiB + 8L * animation.Length + 4096,
                memory.Estimate.CompanionBytes);
            Assert.InRange(memory.Estimate.RequiredAvailableBytes, 5L * 1024 * MiB, 6L * 1024 * MiB);
        }
        else
        {
            Assert.Equal(conservative.RequiredAvailableBytes, memory.Estimate.RequiredAvailableBytes);
        }
        if (recognized)
        {
            Assert.True(item.Outcome == ModelItemOutcome.Converted, item.Reason);
            var bytes = await File.ReadAllBytesAsync(output, token);
            var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12, 4));
            using var json = JsonDocument.Parse(bytes.AsMemory(20, length));
            Assert.Equal("root-placement", Assert.Single(json.RootElement.GetProperty("animations").EnumerateArray())
                .GetProperty("name").GetString());
        }
        else
        {
            Assert.NotEqual(ModelItemOutcome.Converted, item.Outcome);
            Assert.False(File.Exists(output));
        }
    }
}
