// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks fidelity command registration and report routing without entering model memory admission.</summary>
public sealed class ModelFidelityCommandTests
{
    /// <summary>Each supported writer is explicit while scale, source ownership and animation retain their defaults.</summary>
    /// <param name="format">The selected registered writer.</param>
    [Theory]
    [InlineData("glb")]
    [InlineData("blend")]
    public void RoutesWithExplicitWriterAndUnits(string format)
    {
        var parsed = Program.BuildRootCommand().Parse(["mesh", "fidelity", "model.ase", "--format", format,
            "--source-meters-per-unit", "0.01"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("fidelity", parsed.CommandResult.Command.Name);
        Assert.Equal("model.ase", parsed.GetValue<string>("input"));
        Assert.Equal(format, Value<string>(parsed, "--format"));
        Assert.Equal(0.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.Equal(1d, Value<double>(parsed, "--scale"));
        Assert.False(Value<bool>(parsed, "--json"));
        Assert.Null(Value<string>(parsed, "--source-root"));
        Assert.Null(Value<int?>(parsed, "--omt-shape-ordinal"));
        Assert.Null(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Null(Value<string>(parsed, "--granny-animation-source"));
        Assert.Null(Value<string>(parsed, "--granny-animation-occurrence"));
        Assert.True(Program.IsCliMode(["mesh", "fidelity", "model.ase"]));
        Assert.Single(parsed.CommandResult.Command.Arguments);
        Assert.DoesNotContain(parsed.CommandResult.Command.Options, option => option.Name is "--overwrite" or "--report");
    }

    /// <summary>Fidelity shares exact companion selection while keeping the named input independent of its source root.</summary>
    [Fact]
    public void RetainsExplicitGrannySelectionScaleAndJson()
    {
        var parsed = MeshCommand.Create().Parse(["fidelity", "game/models/body.gr2", "--format", "blend",
            "--source-meters-per-unit", "1", "--scale", "2.5", "--json", "--source-root", "game",
            "--granny-own-animation", "false", "--granny-animation-source", "./clips/Idle.gr2",
            "--granny-animation-occurrence", "clip-entry-7"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("game/models/body.gr2", parsed.GetValue<string>("input"));
        Assert.Equal("game", Value<string>(parsed, "--source-root"));
        Assert.Equal(2.5, Value<double>(parsed, "--scale"));
        Assert.True(Value<bool>(parsed, "--json"));
        Assert.False(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Equal("./clips/Idle.gr2", Value<string>(parsed, "--granny-animation-source"));
        Assert.Equal("clip-entry-7", Value<string>(parsed, "--granny-animation-occurrence"));
        var omt = MeshCommand.Create().Parse(["fidelity", "container.omt", "--format", "glb",
            "--source-meters-per-unit", "1", "--omt-shape-ordinal", "17"]);
        Assert.Empty(omt.Errors);
        Assert.Equal(17, Value<int?>(omt, "--omt-shape-ordinal"));
    }

    /// <summary>Writer and source-unit declarations remain mandatory, and incompatible animation choices cannot execute.</summary>
    [Fact]
    public void RejectsIncompleteAndConflictingSelections()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["fidelity", "model.ase", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "model.ase", "--format", "glb"]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "--format", "glb", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "model.ase", "--format", "obj", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "model.ase", "--format", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "model.grn", "--format", "glb", "--source-meters-per-unit", "1",
            "--granny-own-animation", "true", "--granny-animation-source", "idle.grn"]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "model.grn", "--format", "glb", "--source-meters-per-unit", "1",
            "--granny-animation-occurrence", "clip-entry-7"]).Errors);
    }

    /// <summary>Fidelity reuses the invariant positive-number validation applied by conversion.</summary>
    /// <param name="number">An invalid source unit or scale spelling.</param>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("0,25")]
    public void RejectsInvalidNumericDeclarations(string number)
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["fidelity", "model.ase", "--format", "glb", "--source-meters-per-unit", number]).Errors);
        Assert.NotEmpty(command.Parse(["fidelity", "model.ase", "--format", "glb", "--source-meters-per-unit", "1",
            "--scale", number]).Errors);
    }

    /// <summary>A bounded content rejection uses the existing report schema and leaves every borrowed channel open.</summary>
    /// <param name="json">Whether the caller requested JSON instead of text.</param>
    /// <returns>Completion after the actual command has reported the non-model input.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonModelUsesSharedReportWithoutCreatingOutput(bool json)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(directory.Root, "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        await File.WriteAllTextAsync(input, "This is not a model.", token);
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var report = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelFidelityCommand.ExecuteAsync(input, "glb", 1, .01, json, text, report,
            error, null, null, directory.Root, token);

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

    /// <summary>Cancellation before source mapping leaves report channels untouched and preserves the standard exit code.</summary>
    /// <returns>Completion after the command declines the canceled invocation.</returns>
    [Fact]
    public async Task PreCanceledInvocationDoesNotWriteOrCloseOutput()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var report = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelFidelityCommand.ExecuteAsync("unused.ase", "glb", 1, 1, true, text, report,
            error, null, null, null, cancellation.Token);

        Assert.Equal(130, exitCode);
        Assert.Empty(text.ToString());
        Assert.Empty(error.ToString());
        Assert.Equal(0, report.Length);
        Assert.True(report.CanWrite);
    }

    /// <summary>Reads a registered option without relying on its display order.</summary>
    /// <typeparam name="T">The registered value type.</typeparam>
    /// <param name="parsed">The selected command parse.</param><param name="name">The stable option name.</param>
    /// <returns>The parsed or omitted value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) => parsed.GetValue(
        parsed.CommandResult.Command.Options.OfType<Option<T>>().Single(option => option.Name == name));
}
