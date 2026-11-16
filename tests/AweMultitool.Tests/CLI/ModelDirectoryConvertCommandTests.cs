// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks recursive conversion through the production command, reader registry, planner and GLB writer.</summary>
public sealed class ModelDirectoryConvertCommandTests
{
    /// <summary>Distinct nested and original OMT occurrences survive a malformed sibling without claiming companion output names.</summary>
    [Fact]
    public async Task MixedDirectoryPreservesOriginalIdentitiesAndSuccessfulGeometry()
    {
        using var fixture = new ModelExportTestDirectory();
        using var canvas = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var root = Path.Combine(fixture.Root, "game");
        var input = Path.Combine(root, "models");
        var output = Path.Combine(fixture.Root, "converted");
        var ase = AseSourceAppearanceFixture.Ase(true);
        var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["a/same.bin"] = Encoding.UTF8.GetBytes(ase),
            ["b/same.ase"] = Encoding.UTF8.GetBytes(ase.Replace("*MESH_VERTEX 0 0 0 0",
                "*MESH_VERTEX 0 4 0 0", StringComparison.Ordinal)),
            ["archive/repeated.bin"] = await ModelDirectorySourceTests.InterleavedContainerAsync(canvas.Payload, token),
            ["bad/broken.ase"] = Encoding.UTF8.GetBytes(ase.Replace("*MESH_NUMVERTEX 4",
                "*MESH_NUMVERTEX 5", StringComparison.Ordinal)),
            ["revisions/old.omt"] = [.. "0MF3"u8, 0, 0, 0, 0],
            ["a/same.png"] = AseSourceAppearanceFixture.Png(new Rgba32(20, 40, 60, 255)),
            ["notes.txt"] = "not a model"u8.ToArray()
        };
        foreach (var (relative, bytes) in originals)
            await ModelDirectorySourceTests.WriteAsync(input, relative, bytes, token);
        var options = new Dictionary<string, string> { [GrannyModelSourceOptions.OwnAnimationOption] = "false" };
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new MemoryStream();

        var exitCode = await ModelConvertCommand.ExecuteAsync(input, output, "glb", 1, false, 1,
            text, error, null, options, root, null, json, false, ModelWorkflowTestMemory.CreateGate(), token);

        Assert.Equal(1, exitCode);
        Assert.Empty(text.ToString());
        Assert.Empty(error.ToString());
        using var report = JsonDocument.Parse(json.GetBuffer().AsMemory(0, checked((int)json.Length)));
        Assert.False(report.RootElement.GetProperty("canceled").GetBoolean());
        Assert.False(report.RootElement.GetProperty("memoryStopped").GetBoolean());
        Assert.Empty(report.RootElement.GetProperty("planErrors").EnumerateArray());
        var items = report.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(6, items.Length);
        var failed = Assert.Single(items, item => item.GetProperty("outcome").GetString() == "Failed");
        Assert.Equal("bad/broken.ase", failed.GetProperty("relativePath").GetString());
        Assert.False(File.Exists(failed.GetProperty("outputPath").GetString()));
        Assert.NotEmpty(failed.GetProperty("reason").GetString()!);
        var unsupported = Assert.Single(items, item => item.GetProperty("outcome").GetString() == "Unsupported");
        Assert.Equal("revisions/old.omt", unsupported.GetProperty("relativePath").GetString());
        Assert.False(File.Exists(unsupported.GetProperty("outputPath").GetString()));
        var converted = items.Where(item => item.GetProperty("outcome").GetString() == "Converted").ToArray();
        Assert.Equal(4, converted.Length);
        foreach (var item in items)
        {
            var relative = item.GetProperty("relativePath").GetString()!;
            Assert.Equal("models/" + relative, item.GetProperty("source").GetProperty("path").GetString());
            Assert.Equal(input, item.GetProperty("inputDirectory").GetString());
            Assert.Equal(Path.Combine(input, relative.Replace('/', Path.DirectorySeparatorChar)),
                item.GetProperty("physicalInputPath").GetString());
            Assert.False(item.GetProperty("explicitlyNamed").GetBoolean());
        }
        foreach (var item in converted)
        {
            var relative = item.GetProperty("relativePath").GetString()!;
            var ordinal = item.GetProperty("source").GetProperty("occurrenceId").GetString();
            var expectedRelative = ordinal switch
            {
                "omt-shape:1" => "archive/repeated.shape-1.glb",
                "omt-shape:3" => "archive/repeated.shape-3.glb",
                _ => Path.ChangeExtension(relative, ".glb")
            };
            var path = item.GetProperty("outputPath").GetString()!;
            Assert.Equal(Path.Combine(output, expectedRelative.Replace('/', Path.DirectorySeparatorChar)), path);
            Assert.True(item.GetProperty("memory").GetProperty("estimate").GetProperty("requiredAvailableBytes")
                .GetInt64() >= ModelMemoryEstimate.MinimumAvailableBytes);
            var model = ModelRoot.Load(path);
            var primitive = Assert.Single(Assert.Single(model.LogicalMeshes).Primitives);
            var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
            Assert.Equal(3, primitive.GetIndexAccessor().Count);
            var expected = ordinal switch
            {
                "omt-shape:1" => new Vector3(1, 2, 6),
                "omt-shape:3" => new Vector3(9, 2, 6),
                _ => relative.StartsWith("b/", StringComparison.Ordinal) ? new Vector3(4, 0, 0) : Vector3.Zero
            };
            Assert.Equal(expected, positions[0]);
        }
        Assert.Equal(4, Directory.GetFiles(output, "*.glb", SearchOption.AllDirectories).Length);
        foreach (var (relative, bytes) in originals)
        {
            var path = Path.Combine(input, relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path, token));
            await using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.True(exclusive.CanRead);
        }
    }

    /// <summary>Unsupported discovered content is reported while an entirely non-model directory fails before output creation.</summary>
    /// <param name="unsupported">Whether one recognized unsupported container accompanies the non-model file.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonConvertibleDirectoryHasExplicitAccounting(bool unsupported)
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(fixture.Root, "models");
        var output = Path.Combine(fixture.Root, "converted");
        await ModelDirectorySourceTests.WriteAsync(input, "notes.txt", "not a model"u8.ToArray(), token);
        if (unsupported)
            await ModelDirectorySourceTests.WriteAsync(input, "old.omt", [.. "0MF3"u8, 0, 0, 0, 0], token);
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new MemoryStream();

        var exitCode = await ModelConvertCommand.ExecuteAsync(input, output, "glb", 1, false, 1,
            text, error, null, null, null, null, json, token);

        Assert.Equal(unsupported ? 0 : 1, exitCode);
        Assert.Empty(text.ToString());
        Assert.False(Directory.Exists(output));
        if (unsupported)
        {
            Assert.Empty(error.ToString());
            using var report = JsonDocument.Parse(json.GetBuffer().AsMemory(0, checked((int)json.Length)));
            var item = Assert.Single(report.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("Unsupported", item.GetProperty("outcome").GetString());
            Assert.False(item.GetProperty("explicitlyNamed").GetBoolean());
        }
        else
        {
            Assert.Equal(0, json.Length);
            Assert.Contains("At least one model input", error.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>Cancellation and source-directory output protection prevent publication even when overwrite is enabled.</summary>
    /// <param name="canceled">Whether cancellation precedes discovery instead of exercising the planner's source guard.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefusedDirectoryLeavesOriginalFilesIntact(bool canceled)
    {
        using var fixture = new ModelExportTestDirectory();
        var input = Path.Combine(fixture.Root, "models");
        var bytes = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true));
        var path = await ModelDirectorySourceTests.WriteAsync(input, "sub/model.ase", bytes,
            TestContext.Current.CancellationToken);
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new MemoryStream();
        var token = canceled ? new CancellationToken(true) : TestContext.Current.CancellationToken;

        var exitCode = await ModelConvertCommand.ExecuteAsync(input, input, "glb", 1, true, 1,
            text, error, null, null, null, null, json, token);

        Assert.Equal(canceled ? 130 : 2, exitCode);
        Assert.Empty(error.ToString());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(input, "*", SearchOption.AllDirectories)));
        if (canceled) Assert.Equal(0, json.Length);
        else
        {
            using var report = JsonDocument.Parse(json.GetBuffer().AsMemory(0, checked((int)json.Length)));
            Assert.Contains(report.RootElement.GetProperty("planErrors").EnumerateArray(),
                issue => issue.GetProperty("code").GetString() == "output-is-input-directory");
        }
    }
}
