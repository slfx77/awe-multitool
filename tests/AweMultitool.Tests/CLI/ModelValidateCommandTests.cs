// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks normalized-model validation routing without adding writer or source-unit requirements.</summary>
public sealed class ModelValidateCommandTests
{
    /// <summary>Validation requires only one input and keeps unknown units and omitted reader selections intact.</summary>
    [Fact]
    public void RoutesWithoutWriterOrPhysicalUnits()
    {
        var parsed = Program.BuildRootCommand().Parse(["mesh", "validate", "model.ase"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("validate", parsed.CommandResult.Command.Name);
        Assert.Equal("model.ase", parsed.GetValue<string>("input"));
        Assert.Null(Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.Null(Value<string>(parsed, "--source-root"));
        Assert.Null(Value<int?>(parsed, "--omt-shape-ordinal"));
        Assert.Null(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Null(Value<string>(parsed, "--granny-animation-source"));
        Assert.Null(Value<string>(parsed, "--granny-animation-occurrence"));
        Assert.False(Value<bool>(parsed, "--json"));
        Assert.Single(parsed.CommandResult.Command.Arguments);
        Assert.DoesNotContain(parsed.CommandResult.Command.Options,
            option => option.Name is "--format" or "--scale" or "--overwrite" or "--report");
        Assert.True(Program.IsCliMode(["mesh", "validate", "model.ase"]));
    }

    /// <summary>Source-root, occurrence and unit declarations remain independent of the one named model.</summary>
    [Fact]
    public void RetainsExplicitSourceSelectionsAndJson()
    {
        var parsed = MeshCommand.Create().Parse(["validate", "game/models/body.gr2", "--source-root", "game",
            "--source-meters-per-unit", "0.01", "--granny-own-animation", "false",
            "--granny-animation-source", "./clips/Idle.gr2", "--granny-animation-occurrence", "clip-entry-7", "--json"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("game/models/body.gr2", parsed.GetValue<string>("input"));
        Assert.Equal("game", Value<string>(parsed, "--source-root"));
        Assert.Equal(.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.False(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Equal("./clips/Idle.gr2", Value<string>(parsed, "--granny-animation-source"));
        Assert.Equal("clip-entry-7", Value<string>(parsed, "--granny-animation-occurrence"));
        Assert.True(Value<bool>(parsed, "--json"));
        var omt = MeshCommand.Create().Parse(["validate", "container.omt", "--omt-shape-ordinal", "17"]);
        Assert.Empty(omt.Errors);
        Assert.Equal(17, Value<int?>(omt, "--omt-shape-ordinal"));
        Assert.Null(Value<double?>(omt, "--source-meters-per-unit"));
    }

    /// <summary>Missing inputs, malformed declarations and conflicting clips preserve existing usage-error behavior.</summary>
    [Fact]
    public void RejectsInvalidSelections()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["validate"]).Errors);
        Assert.NotEmpty(command.Parse(["validate", "model.ase", "--source-meters-per-unit", "0"]).Errors);
        Assert.NotEmpty(command.Parse(["validate", "model.ase", "--source-meters-per-unit", "NaN"]).Errors);
        Assert.NotEmpty(command.Parse(["validate", "container.omt", "--omt-shape-ordinal", "-1"]).Errors);
        Assert.NotEmpty(command.Parse(["validate", "model.grn", "--granny-own-animation", "sometimes"]).Errors);
        Assert.NotEmpty(command.Parse(["validate", "model.grn", "--granny-own-animation", "true",
            "--granny-animation-source", "idle.grn"]).Errors);
        Assert.NotEmpty(command.Parse(["validate", "model.grn", "--granny-animation-occurrence", "entry-7"]).Errors);
    }

    /// <summary>The loose-file command reports content rejection through the existing schema with no writer reports or new files.</summary>
    /// <param name="json">Whether the caller selected JSON instead of text.</param>
    /// <returns>Completion after the production convenience path retires its source owner.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonModelReportKeepsSharedSchemaAndBorrowedChannels(bool json)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(directory.Root, "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        await File.WriteAllTextAsync(input, "This is not a model.", token);
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var report = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelValidateCommand.ExecuteAsync(input, null, json, text, report, error,
            null, null, directory.Root, token);

        Assert.Equal(1, exitCode);
        Assert.Empty(error.ToString());
        Assert.True(report.CanWrite);
        Assert.Equal(input, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
        if (json)
        {
            Assert.Empty(text.ToString());
            using var document = JsonDocument.Parse(report.ToArray());
            Assert.Equal("multitool.mesh-info/1", document.RootElement.GetProperty("schema").GetString());
            Assert.Equal("NotAModel", document.RootElement.GetProperty("status").GetString());
            Assert.Equal("models/ordinary.txt", document.RootElement.GetProperty("source").GetProperty("path").GetString());
            Assert.Equal(exitCode, document.RootElement.GetProperty("exitCode").GetInt32());
            Assert.Empty(document.RootElement.GetProperty("writers").EnumerateArray());
        }
        else
        {
            Assert.Equal(0, report.Length);
            Assert.Contains("NotAModel", text.ToString(), StringComparison.Ordinal);
        }
        await text.WriteAsync("still open".AsMemory(), token);
        await error.WriteAsync("still open".AsMemory(), token);
    }

    /// <summary>Pre-canceled validation returns 130 without reading input or writing or closing borrowed output.</summary>
    /// <returns>Completion after the canceled command returns.</returns>
    [Fact]
    public async Task PreCanceledValidationLeavesChannelsUntouched()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var report = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelValidateCommand.ExecuteAsync("unused.ase", null, true, text, report, error,
            null, null, null, cancellation.Token);

        Assert.Equal(130, exitCode);
        Assert.Empty(text.ToString());
        Assert.Empty(error.ToString());
        Assert.Equal(0, report.Length);
        Assert.True(report.CanWrite);
    }

    /// <summary>Reads one typed option by its stable command name.</summary>
    /// <typeparam name="T">The registered option type.</typeparam>
    /// <param name="parsed">The command parse.</param><param name="name">The option name.</param>
    /// <returns>The parsed or omitted value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) => parsed.GetValue(
        parsed.CommandResult.Command.Options.OfType<Option<T>>().Single(option => option.Name == name));
}
