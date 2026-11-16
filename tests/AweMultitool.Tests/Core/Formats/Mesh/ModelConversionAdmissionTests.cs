// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks that explicit observations retain admission refusal through the CLI and GUI conversion job.</summary>
public sealed class ModelConversionAdmissionTests
{
    /// <summary>An undersized host prevents publication while preserving source bytes and terminal reporting.</summary>
    /// <param name="useJob">Whether to enter through the GUI job instead of the CLI adapter.</param>
    /// <returns>Completion after admission refusal and source retirement, without a real timeout delay.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InsufficientCapacityStopsBeforePublishing(bool useJob)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var fixture = await AseRgba16DdsConversionFixture.CreateAsync(Path.Combine(directory.Root, "source"), 11, token);
        var output = Path.Combine(directory.Root, "export", "selected.glb");
        using var report = new MemoryStream();
        var gate = ModelWorkflowTestMemory.CreateDeniedGate();

        if (useJob)
        {
            await using var source = await ModelFileSource.OpenAsync(fixture.ModelPath, fixture.Root, token);
            var request = ModelWorkflow.CreateConversionRequest([source.Input], output, new ModelConvertOptions(), 1,
                null, null, null, report, token);
            ModelConvertResult? completed = null;
            var operation = new ModelExportJobOperation(conversion: ModelWorkflowTestMemory.CreateConversionOperation(gate));

            var written = await operation.ExecuteAsync(new ModelExportJobRequest(request, result => completed = result), token);

            Assert.False(written);
            var result = Assert.IsType<ModelConvertResult>(completed);
            Assert.Equal(1, result.ExitCode);
            Assert.True(result.MemoryStopped);
            Assert.False(result.Canceled);
            Assert.Null(result.ReportFailure);
            var item = Assert.Single(result.Items);
            Assert.Same(source.Input, item.Item.Input);
            Assert.Equal(ModelItemOutcome.NotAttempted, item.Outcome);
            Assert.Equal(0, item.BytesWritten);
            Assert.Null(item.CleanupFailure);
            Assert.Null(item.UnretiredInput);
            Assert.Null(item.UnretiredCache);
        }
        else
        {
            using var text = new StringWriter(CultureInfo.InvariantCulture);
            using var error = new StringWriter(CultureInfo.InvariantCulture);
            var exitCode = await ModelConvertCommand.ExecuteAsync(fixture.ModelPath, output, "glb", 1, false, 1,
                text, error, null, null, fixture.Root, null, report, false, gate, token);

            Assert.Equal(1, exitCode);
            Assert.Empty(text.ToString());
            Assert.Empty(error.ToString());
        }

        Assert.True(report.CanWrite);
        using var document = JsonDocument.Parse(report.ToArray());
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("exitCode").GetInt32());
        Assert.True(root.GetProperty("memoryStopped").GetBoolean());
        Assert.False(root.GetProperty("canceled").GetBoolean());
        var reported = Assert.Single(root.GetProperty("items").EnumerateArray());
        Assert.Equal("NotAttempted", reported.GetProperty("outcome").GetString());
        Assert.Equal(0, reported.GetProperty("bytesWritten").GetInt64());
        Assert.False(File.Exists(output));
        var outputDirectory = Path.GetDirectoryName(output)!;
        if (Directory.Exists(outputDirectory))
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(outputDirectory));
        }
        await fixture.AssertUnchangedAsync(token);
    }
}
