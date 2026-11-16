// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks explicit archive conversion against real compressed records and independently read GLB geometry and artwork.</summary>
public sealed class ModelArchiveConvertCommandTests
{
    private static readonly string[] ConvertedShapeOccurrences =
        ["0/omt-shape:1", "0/omt-shape:3", "2/omt-shape:1", "2/omt-shape:3"];

    /// <summary>The archive route is opt-in and preserves the existing positional conversion syntax.</summary>
    /// <param name="archive">Whether the caller explicitly requests archive expansion.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArchiveExpansionIsExplicit(bool archive)
    {
        string[] arguments = ["mesh", "convert", "data1.hdr", "outputs", "--source-meters-per-unit", "0.01",
            .. (archive ? new[] { "--archive" } : Array.Empty<string>())];
        var parsed = Program.BuildRootCommand().Parse(arguments);

        Assert.Empty(parsed.Errors);
        var option = Assert.Single(parsed.CommandResult.Command.Options.OfType<Option<bool>>(), value => value.Name == "--archive");
        Assert.Equal(archive, parsed.GetValue(option));
        Assert.Equal("data1.hdr", parsed.GetValue<string>("input"));
        Assert.Equal("outputs", parsed.GetValue<string>("output_path"));
    }

    /// <summary>Archive discovery rejects loose-file companion roots and single-shape selection without changing their ordinary syntax.</summary>
    /// <param name="option">The existing option that conflicts with whole-archive discovery.</param>
    /// <param name="value">A valid value for that option outside archive mode.</param>
    [Theory]
    [InlineData("--source-root", "companions")]
    [InlineData("--omt-shape-ordinal", "1")]
    public void ArchiveModeRejectsIncompatibleSelections(string option, string value)
    {
        var command = Program.BuildRootCommand();
        string[] ordinary = ["mesh", "convert", "source.omt", "outputs", "--source-meters-per-unit", "1", option, value];

        Assert.Empty(command.Parse(ordinary).Errors);
        var archive = command.Parse([.. ordinary, "--archive"]);

        Assert.Contains(archive.Errors, failure => failure.Message.Contains("--archive", StringComparison.Ordinal) &&
            failure.Message.Contains(option, StringComparison.Ordinal));
    }

    /// <summary>Raw and compressed duplicate records retain each original inner shape around one malformed source.</summary>
    [Fact]
    public async Task ArchiveWorkflowConvertsExactShapesAndKeepsSuccessfulOutputs()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        using var output = new ModelExportTestDirectory();
        var (cabinet, _) = await ModelArchiveSourceTests.CreateCabinetAsync(artwork.Payload, token);
        using var fixture = cabinet;
        var headerHash = await HashFileAsync(fixture.Header, token);
        var volumeHash = await HashFileAsync(fixture.Volume, token);
        var reportPath = Path.Combine(fixture.Root, "archive-result.json");
        using var json = new MemoryStream();
        var options = new Dictionary<string, string> { [GrannyModelSourceOptions.OwnAnimationOption] = "false" };

        var result = await ModelWorkflow.ConvertArchiveAsync(fixture.Header, output.Root, "glb", 2, false,
            .01, options, reportPath, json, ModelWorkflowTestMemory.CreateGate(), token);

        Assert.True(result.Plan.CanExecute);
        Assert.Equal(1, result.ExitCode);
        Assert.False(result.MemoryStopped);
        Assert.False(result.Canceled);
        Assert.Equal(5, result.Items.Count);
        Assert.All(result.Items, item =>
        {
            Assert.False(item.Item.Input.ExplicitlyNamed);
            Assert.Equal(fixture.Header, item.Item.Input.PhysicalInputPath);
            Assert.Null(item.UnretiredInput);
            Assert.Null(item.UnretiredCache);
            Assert.Null(item.CleanupFailure);
        });
        var failed = Assert.Single(result.Items, item => item.Outcome == ModelItemOutcome.Failed);
        Assert.Equal("1", failed.Item.Input.Source.Reference.OccurrenceId);
        Assert.NotEmpty(failed.Reason!);
        Assert.False(File.Exists(failed.Item.OutputPath));
        var converted = result.Items.Where(item => item.Outcome == ModelItemOutcome.Converted).ToArray();
        Assert.Equal(4, converted.Length);
        Assert.Equal(ConvertedShapeOccurrences,
            converted.Select(item => item.Item.Input.Source.Reference.OccurrenceId).Order(StringComparer.Ordinal));
        foreach (var item in converted)
        {
            var input = item.Item.Input;
            var outer = input.Source.Reference.OccurrenceId![0] - '0';
            var ordinal = input.ReaderOptions[OmtModelSelection.OptionName];
            Assert.Single(input.ReaderOptions);
            var expected = Path.Combine(output.Root, "data1", "models",
                $"repeated.entry-{outer:D8}.shape-{ordinal}.glb");
            Assert.Equal(expected, item.Item.OutputPath);
            Assert.True(item.Memory!.Estimate.RequiredAvailableBytes >= ModelMemoryEstimate.MinimumAvailableBytes);
            AssertOutput(expected, ordinal == "3", outer == 2);
        }
        Assert.Equal(4, Directory.GetFiles(output.Root, "*.glb", SearchOption.AllDirectories).Length);
        using var report = JsonDocument.Parse(json.GetBuffer().AsMemory(0, checked((int)json.Length)));
        Assert.Equal(result.ExitCode, report.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal(5, report.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(reportPath, result.ReportPath);
        Assert.Equal(reportPath, report.RootElement.GetProperty("requestedReportPath").GetString());
        await using (var published = new FileStream(reportPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            using var fileReport = await JsonDocument.ParseAsync(published, cancellationToken: token);
            Assert.Equal(result.ExitCode, fileReport.RootElement.GetProperty("exitCode").GetInt32());
            Assert.Equal(5, fileReport.RootElement.GetProperty("items").GetArrayLength());
        }
        Assert.True(json.CanWrite);
        Assert.Equal(headerHash, await HashFileAsync(fixture.Header, token));
        Assert.Equal(volumeHash, await HashFileAsync(fixture.Volume, token));
        await using var exclusive = new FileStream(fixture.Volume, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.True(exclusive.CanRead);
    }

    /// <summary>Pre-cancellation prevents archive admission, conversion output and report publication.</summary>
    [Fact]
    public async Task CanceledArchiveWorkflowDoesNotPublish()
    {
        using var output = new ModelExportTestDirectory();
        using var json = new MemoryStream();
        var token = new CancellationToken(true);

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModelWorkflow.ConvertArchiveAsync(
            Path.Combine(output.Root, "not-opened.hdr"), output.Root, "glb", 1, false, 1, null, null, json, token));

        Assert.Equal(token, failure.CancellationToken);
        Assert.False(Directory.Exists(output.Root));
        Assert.Equal(0, json.Length);
    }

    /// <summary>Reads the writer's actual triangle, output-space transform and selected record's encoded artwork independently.</summary>
    private static void AssertOutput(string path, bool secondShape, bool secondRecord)
    {
        var model = ModelRoot.Load(path);
        var primitive = Assert.Single(Assert.Single(model.LogicalMeshes).Primitives);
        var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
        var first = new Vector3(secondShape ? 9 : 1, 2, 6);
        Assert.Equal(new[] { first, new Vector3(3, 2, 6), new Vector3(1, 4, 6) }, positions);
        Assert.Equal(3, primitive.GetIndexAccessor().Count);
        var node = Assert.Single(model.LogicalNodes, value => value.Mesh is not null);
        Assert.True(Vector3.Distance(new Vector3(first.X * .02f, .04f, -.12f),
            Vector3.Transform(first, node.WorldMatrix)) < 1e-6f);
        var material = Assert.Single(model.LogicalMaterials);
        Assert.Same(material, primitive.Material);
        var channel = material.FindChannel("BaseColor");
        Assert.True(channel.HasValue);
        var image = Assert.Single(model.LogicalImages);
        Assert.Same(image, channel.Value.Texture!.PrimaryImage);
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(image.Content.Content.Span);
        Assert.Equal(3, pixels.Width);
        Assert.Equal(2, pixels.Height);
        Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
        Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        Assert.Equal(new Rgba32(0xdd, 0xee, secondRecord ? (byte)0xbf : (byte)0xff, 255), pixels[2, 1]);
    }

    /// <summary>Hashes original archive volumes through bounded stream reads without materializing their complete payloads.</summary>
    private static async Task<byte[]> HashFileAsync(string path, CancellationToken token)
    {
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await SHA256.HashDataAsync(source, token);
    }
}
