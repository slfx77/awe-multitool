// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks conversion report routing with non-model inputs that finish before heavy memory admission.</summary>
public sealed class ModelConvertCommandTests
{
    /// <summary>Shared JSON reaches the borrowed stream without text, and published file paths remain discoverable on stderr.</summary>
    /// <param name="fileReport">Whether a separate report file is requested alongside stdout JSON.</param>
    /// <returns>Completion after the real command has reported the bounded non-model result.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JsonOutputContainsOnlyTheSharedReportAndLeavesStreamOpen(bool fileReport)
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = await WriteNonModelAsync(fixture, token);
        var output = Path.Combine(fixture.Root, "chosen.glb");
        var reportPath = fileReport ? Path.Combine(fixture.Root, "report.json") : null;
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new MemoryStream();

        var exitCode = await ModelConvertCommand.ExecuteAsync(input, output, "glb", 1, false, 1,
            text, error, null, null, fixture.Root, reportPath, json, token);

        Assert.Equal(1, exitCode);
        Assert.Empty(text.ToString());
        Assert.True(json.CanWrite);
        using var report = JsonDocument.Parse(json.GetBuffer().AsMemory(0, checked((int)json.Length)));
        Assert.Equal(1, report.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(exitCode, report.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal(reportPath, report.RootElement.GetProperty("requestedReportPath").GetString());
        Assert.Equal("NotAModel", Assert.Single(report.RootElement.GetProperty("items").EnumerateArray())
            .GetProperty("outcome").GetString());
        Assert.False(File.Exists(output));
        if (fileReport)
        {
            Assert.True(File.Exists(reportPath));
            Assert.Equal("report: " + reportPath + Environment.NewLine, error.ToString());
        }
        else Assert.Empty(error.ToString());
    }

    /// <summary>The original command overload still produces text accounting without requiring a JSON destination.</summary>
    /// <returns>Completion after the legacy overload has reported the same non-model outcome.</returns>
    [Fact]
    public async Task ExistingOverloadRetainsTextOutput()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = await WriteNonModelAsync(fixture, token);
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelConvertCommand.ExecuteAsync(input, Path.Combine(fixture.Root, "chosen.glb"),
            "glb", 1, false, 1, text, error, token);

        Assert.Equal(1, exitCode);
        Assert.Contains("NotAModel:", text.ToString(), StringComparison.Ordinal);
        Assert.Contains("exit code: 1", text.ToString(), StringComparison.Ordinal);
        Assert.Empty(error.ToString());
        await text.WriteAsync("still open".AsMemory(), token);
    }

    /// <summary>A failed borrowed JSON destination is reported on stderr without mixing text into stdout.</summary>
    /// <returns>Completion after Shared returns the independent report failure to the command.</returns>
    [Fact]
    public async Task JsonReportFailureIsWrittenToErrorWithoutClosingTheStream()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = await WriteNonModelAsync(fixture, token);
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new MemoryStream([], writable: false);

        var exitCode = await ModelConvertCommand.ExecuteAsync(input, Path.Combine(fixture.Root, "chosen.glb"),
            "glb", 1, false, 1, text, error, null, null, null, null, json, token);

        Assert.Equal(1, exitCode);
        Assert.Empty(text.ToString());
        Assert.Contains("Stream report:", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("writable", error.ToString(), StringComparison.Ordinal);
        Assert.True(json.CanRead);
        Assert.Equal(0, json.Length);
    }

    /// <summary>Creates one tiny file that cannot be mistaken for any registered model format.</summary>
    /// <param name="fixture">The validated temporary-directory owner.</param>
    /// <param name="token">The test cancellation token.</param>
    /// <returns>The named input file used by the production workflow.</returns>
    private static async Task<string> WriteNonModelAsync(ModelExportTestDirectory fixture, CancellationToken token)
    {
        Directory.CreateDirectory(fixture.Root);
        var input = Path.Combine(fixture.Root, "ordinary.txt");
        await File.WriteAllTextAsync(input, "This file is not a model.", token);
        return input;
    }
}
