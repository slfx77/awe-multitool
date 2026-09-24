// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks the package route, reader choices and terminal reporting without external tools or model memory admission.</summary>
public sealed class ModelPackageCommandTests
{
    /// <summary>The route requires exact input/output paths and units while retaining conservative scale and replacement defaults.</summary>
    [Fact]
    public void RoutesWithExactDestinationAndExplicitUnits()
    {
        var parsed = Program.BuildRootCommand().Parse(["mesh", "package", "model.ase", "chosen.zip",
            "--source-meters-per-unit", "0.01"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("package", parsed.CommandResult.Command.Name);
        Assert.Equal("model.ase", parsed.GetValue<string>("input"));
        Assert.Equal("chosen.zip", parsed.GetValue<string>("output_path"));
        Assert.Equal(0.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.Equal(1d, Value<double>(parsed, "--scale"));
        Assert.False(Value<bool>(parsed, "--overwrite"));
        Assert.Null(Value<string>(parsed, "--source-root"));
        Assert.Null(Value<int?>(parsed, "--omt-shape-ordinal"));
        Assert.Null(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Null(Value<string>(parsed, "--granny-animation-source"));
        Assert.Null(Value<string>(parsed, "--granny-animation-occurrence"));
        Assert.True(Program.IsCliMode(["mesh", "package", "model.ase", "chosen.zip"]));
        Assert.DoesNotContain(parsed.CommandResult.Command.Options, option => option.Name is "--format" or "--json" or "--report");
    }

    /// <summary>Selected clips retain original paths and occurrences independently of the package destination.</summary>
    [Fact]
    public void CapturesSourceRootAnimationAndOutputChoices()
    {
        var parsed = MeshCommand.Create().Parse(["package", "game/models/body.gr2", "exports/body.zip",
            "--source-meters-per-unit", "1", "--scale", "2.5", "--overwrite", "--source-root", "game",
            "--granny-own-animation", "false", "--granny-animation-source", "./clips/Idle.gr2",
            "--granny-animation-occurrence", "clip-entry-7"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("game/models/body.gr2", parsed.GetValue<string>("input"));
        Assert.Equal("exports/body.zip", parsed.GetValue<string>("output_path"));
        Assert.Equal("game", Value<string>(parsed, "--source-root"));
        Assert.Equal(2.5, Value<double>(parsed, "--scale"));
        Assert.True(Value<bool>(parsed, "--overwrite"));
        Assert.False(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Equal("./clips/Idle.gr2", Value<string>(parsed, "--granny-animation-source"));
        Assert.Equal("clip-entry-7", Value<string>(parsed, "--granny-animation-occurrence"));
        var omt = MeshCommand.Create().Parse(["package", "container.omt", "shape.zip",
            "--source-meters-per-unit", "1", "--omt-shape-ordinal", "17"]);
        Assert.Empty(omt.Errors);
        Assert.Equal(17, Value<int?>(omt, "--omt-shape-ordinal"));
    }

    /// <summary>Incomplete selections and conflicting animation choices remain parse errors before any source opens.</summary>
    [Fact]
    public void RejectsMissingAndConflictingSelections()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["package", "model.ase", "chosen.zip"]).Errors);
        Assert.NotEmpty(command.Parse(["package", "model.ase", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["package", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["package", "model.ase", "chosen.zip", "--source-meters-per-unit", "1", "--source-root"]).Errors);
        Assert.NotEmpty(command.Parse(["package", "model.grn", "chosen.zip", "--source-meters-per-unit", "1",
            "--granny-own-animation", "true", "--granny-animation-source", "idle.grn"]).Errors);
        Assert.NotEmpty(command.Parse(["package", "model.grn", "chosen.zip", "--source-meters-per-unit", "1",
            "--granny-animation-occurrence", "clip-entry-7"]).Errors);
        Assert.NotEmpty(command.Parse(["package", "container.omt", "chosen.zip", "--source-meters-per-unit", "1",
            "--omt-shape-ordinal", "-1"]).Errors);
    }

    /// <summary>Units and scale reuse conversion's finite, positive invariant-number contract.</summary>
    /// <param name="number">The invalid source-unit or multiplier spelling.</param>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("0,25")]
    public void RejectsInvalidNumericDeclarations(string number)
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["package", "model.ase", "chosen.zip", "--source-meters-per-unit", number]).Errors);
        Assert.NotEmpty(command.Parse(["package", "model.ase", "chosen.zip", "--source-meters-per-unit", "1",
            "--scale", number]).Errors);
    }

    /// <summary>A content rejection reaches Shared's formatter and creates no package or staging directory.</summary>
    /// <returns>Completion after the production command reports the bounded non-model probe.</returns>
    [Fact]
    public async Task NonModelUsesSharedTextAndLeavesBorrowedChannelsOpen()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(directory.Root, "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        await File.WriteAllTextAsync(input, "This is not a model.", token);
        var output = Path.Combine(directory.Root, "exports", "chosen.zip");
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var code = await ModelPackageCommand.ExecuteAsync(input, output, 1, false, .01, text, error,
            null, null, directory.Root, token);

        Assert.Equal(1, code);
        Assert.Contains("NotAModel", text.ToString(), StringComparison.Ordinal);
        Assert.Empty(error.ToString());
        Assert.False(File.Exists(output));
        Assert.Equal(input, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
        await text.WriteAsync("still open".AsMemory(), token);
        await error.WriteAsync("still open".AsMemory(), token);
    }

    /// <summary>The command preserves the terminal skip and original bytes even when cancellation arrives during reporting.</summary>
    /// <param name="cancelDuringReport">Whether the borrowed writer cancels the caller upon receiving its first text.</param>
    /// <returns>Completion after the no-overwrite path reports its skip without model preparation.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingOutputSkipsWithZeroExitCode(bool cancelDuringReport)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(directory.Root, "ordinary.txt");
        var output = Path.Combine(directory.Root, "chosen.zip");
        await File.WriteAllTextAsync(input, "No model preparation is needed for a skip.", token);
        await File.WriteAllTextAsync(output, "original package", token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var text = cancelDuringReport
            ? new CancelingPackageReportWriter(cancellation)
            : new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var code = await ModelPackageCommand.ExecuteAsync(input, output, 1, false, 1, text, error,
            null, null, null, cancellation.Token);

        Assert.Equal(0, code);
        Assert.Equal(cancelDuringReport, cancellation.IsCancellationRequested);
        Assert.Contains("Skipped", text.ToString(), StringComparison.Ordinal);
        Assert.Contains("Blender package only; Blender was not run.", text.ToString(), StringComparison.Ordinal);
        Assert.Empty(error.ToString());
        Assert.Equal("original package", await File.ReadAllTextAsync(output, token));
    }

    /// <summary>Pre-cancellation exits before mapping a source and leaves the borrowed destinations untouched.</summary>
    /// <returns>Completion after the command reports cancellation through its exit code.</returns>
    [Fact]
    public async Task PreCanceledInvocationPreservesExitAndChannels()
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var code = await ModelPackageCommand.ExecuteAsync("unused.ase", "unused.zip", 1, false, 1, text, error,
            null, null, null, canceled.Token);

        Assert.Equal(130, code);
        Assert.Empty(text.ToString());
        Assert.Empty(error.ToString());
    }

    /// <summary>Reads a typed option by its stable name without depending on its display order.</summary>
    /// <typeparam name="T">The registered value type.</typeparam>
    /// <param name="parsed">The selected command parse.</param><param name="name">The stable option name.</param>
    /// <returns>The parsed or default value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) => parsed.GetValue(
        parsed.CommandResult.Command.Options.OfType<Option<T>>().Single(option => option.Name == name));
}
