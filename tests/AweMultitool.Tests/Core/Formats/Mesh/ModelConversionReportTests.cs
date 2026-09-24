// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks AWE report plumbing through the real Shared planner without requiring model memory admission.</summary>
public sealed class ModelConversionReportTests
{
    /// <summary>Request capture retains independent report destinations without opening input or writing to the caller's stream.</summary>
    [Fact]
    public async Task RequestRetainsReportOwnershipAndOldDefaults()
    {
        using var directory = new ModelExportTestDirectory();
        await using var source = new GrannyModelSourceTestSource();
        var item = new ModelSourceItem(source, source.Add("models/body.grn", [], "entry-7"));
        var input = ModelInputItem.File(item, Path.Combine(directory.Root, "body.grn"));
        var output = Path.Combine(directory.Root, "models", "body.glb");
        var reportPath = Path.Combine(directory.Root, "reports", "conversion.json");
        using var report = new MemoryStream();
        var options = new ModelConvertOptions(overwrite: true);
        var request = ModelWorkflow.CreateConversionRequest([input], output, options, 1, null, null,
            reportPath, report, TestContext.Current.CancellationToken);
        var previous = ModelWorkflow.CreateConversionRequest([input], output, options, 1,
            TestContext.Current.CancellationToken);

        Assert.Same(report, request.ReportStream);
        Assert.Equal(reportPath, request.Output.ReportPath);
        Assert.Equal(output, request.Output.OutputPath);
        Assert.Same(input, Assert.Single(request.Output.Inputs));
        Assert.True(request.Output.Options.Overwrite);
        Assert.Null(previous.ReportStream);
        Assert.Null(previous.Output.ReportPath);
        Assert.Equal(0, report.Length);
        Assert.Empty(source.Opened);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Shared publishes a new report beside an existing one regardless of the model overwrite option.</summary>
    /// <param name="overwrite">The independent model-output replacement choice.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileAndStreamReportsPreserveExistingReport(bool overwrite)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await NonModelAsync(directory.Root);
        var reportPath = Path.Combine(directory.Root, "report.json");
        await File.WriteAllTextAsync(reportPath, "original report", TestContext.Current.CancellationToken);
        var output = Path.Combine(directory.Root, "exports", "chosen.glb");
        using var report = new MemoryStream();

        var result = await ModelWorkflow.ConvertAsync(input, output, "glb", 1, overwrite, 1, null, null,
            Path.Combine(directory.Root, "game"), reportPath, report, TestContext.Current.CancellationToken);

        Assert.Equal(ModelItemOutcome.NotAModel, Assert.Single(result.Items).Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.Null(result.ReportFailure);
        Assert.NotNull(result.ReportPath);
        Assert.NotEqual(reportPath, result.ReportPath);
        Assert.Equal(directory.Root, Path.GetDirectoryName(result.ReportPath));
        Assert.Equal("original report", await File.ReadAllTextAsync(reportPath, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(output));
        using var streamed = JsonDocument.Parse(report.ToArray());
        using var file = JsonDocument.Parse(await File.ReadAllBytesAsync(result.ReportPath, TestContext.Current.CancellationToken));
        foreach (var document in new[] { streamed, file })
        {
            Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
            Assert.Equal(reportPath, document.RootElement.GetProperty("requestedReportPath").GetString());
            Assert.Equal(1, document.RootElement.GetProperty("exitCode").GetInt32());
            var row = Assert.Single(document.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("NotAModel", row.GetProperty("outcome").GetString());
            Assert.Equal("models/not-model.grn", row.GetProperty("source").GetProperty("path").GetString());
        }
        Assert.True(report.CanWrite);
        report.WriteByte((byte)' ');
    }

    /// <summary>A failed borrowed destination does not suppress the independently completed report file or change input classification.</summary>
    [Fact]
    public async Task UnwritableStreamKeepsIndependentFileReport()
    {
        using var directory = new ModelExportTestDirectory();
        var input = await NonModelAsync(directory.Root);
        var reportPath = Path.Combine(directory.Root, "report.json");
        using var report = new MemoryStream(new byte[] { 17 }, writable: false);

        var result = await ModelWorkflow.ConvertAsync(input, Path.Combine(directory.Root, "exports"), "glb", 1, false,
            1, null, null, null, reportPath, report, TestContext.Current.CancellationToken);

        Assert.Equal(ModelItemOutcome.NotAModel, Assert.Single(result.Items).Outcome);
        Assert.Equal(reportPath, result.ReportPath);
        Assert.NotNull(result.ReportFailure);
        Assert.Contains("Stream report:", result.ReportFailure, StringComparison.Ordinal);
        Assert.True(report.CanRead);
        Assert.Equal(17, report.ReadByte());
        using var file = JsonDocument.Parse(await File.ReadAllBytesAsync(reportPath, TestContext.Current.CancellationToken));
        Assert.Equal(1, file.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal(result.ReportFailure, file.RootElement.GetProperty("reportFailure").GetString());
    }

    /// <summary>Writes a tiny content-probe failure beneath a distinct companion root; no decoder or writer can run for it.</summary>
    /// <param name="root">The unique fixture-owned temporary directory.</param>
    /// <returns>The explicit loose input path used by the production convenience method.</returns>
    private static async Task<string> NonModelAsync(string root)
    {
        var input = Path.Combine(root, "game", "models", "not-model.grn");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        await File.WriteAllTextAsync(input, "This is not a model.", TestContext.Current.CancellationToken);
        return input;
    }
}
