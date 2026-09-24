// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks document-dump routing and stdout ownership without entering model memory admission.</summary>
public sealed class ModelDumpCommandTests
{
    /// <summary>The dump route needs only one model and defaults to metadata retention with unknown source units.</summary>
    [Fact]
    public void RoutesWithOptionalUnitsAndMetadataDefaults()
    {
        var parsed = Program.BuildRootCommand().Parse(["mesh", "dump", "model.ase"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("dump", parsed.CommandResult.Command.Name);
        Assert.Equal("model.ase", parsed.GetValue<string>("input"));
        Assert.False(Value<bool>(parsed, "--native"));
        Assert.Null(Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.Null(Value<string>(parsed, "--source-root"));
        Assert.Null(Value<int?>(parsed, "--omt-shape-ordinal"));
        Assert.Null(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Null(Value<string>(parsed, "--granny-animation-source"));
        Assert.Null(Value<string>(parsed, "--granny-animation-occurrence"));
        Assert.Single(parsed.CommandResult.Command.Arguments);
        Assert.DoesNotContain(parsed.CommandResult.Command.Options, option => option.Name is "--format" or "--scale" or "--json" or "--overwrite");
        Assert.True(Program.IsCliMode(["mesh", "dump", "model.ase"]));
    }

    /// <summary>Native detail and exact animation identity are captured independently of the original input and relative root.</summary>
    [Fact]
    public void RetainsNativeAndSourceSelections()
    {
        var parsed = MeshCommand.Create().Parse(["dump", "game/models/body.gr2", "--native", "--source-root", "game",
            "--source-meters-per-unit", "0.01", "--granny-own-animation", "false",
            "--granny-animation-source", "./clips/Idle.gr2", "--granny-animation-occurrence", "clip-entry-7"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("game/models/body.gr2", parsed.GetValue<string>("input"));
        Assert.True(Value<bool>(parsed, "--native"));
        Assert.Equal("game", Value<string>(parsed, "--source-root"));
        Assert.Equal(.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.False(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Equal("./clips/Idle.gr2", Value<string>(parsed, "--granny-animation-source"));
        Assert.Equal("clip-entry-7", Value<string>(parsed, "--granny-animation-occurrence"));
        var omt = MeshCommand.Create().Parse(["dump", "container.omt", "--omt-shape-ordinal", "17"]);
        Assert.Empty(omt.Errors);
        Assert.Equal(17, Value<int?>(omt, "--omt-shape-ordinal"));
    }

    /// <summary>Missing input, unsupported output arguments and conflicting clip choices cannot start a dump.</summary>
    [Fact]
    public void RejectsIncompleteAndConflictingSelections()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["dump"]).Errors);
        Assert.NotEmpty(command.Parse(["dump", "model.ase", "unrequested.json"]).Errors);
        Assert.NotEmpty(command.Parse(["dump", "model.ase", "--source-root"]).Errors);
        Assert.NotEmpty(command.Parse(["dump", "container.omt", "--omt-shape-ordinal", "-1"]).Errors);
        Assert.NotEmpty(command.Parse(["dump", "model.grn", "--granny-own-animation", "true",
            "--granny-animation-source", "idle.grn"]).Errors);
        Assert.NotEmpty(command.Parse(["dump", "model.grn", "--granny-animation-occurrence", "clip-entry-7"]).Errors);
    }

    /// <summary>Optional units still reject invalid finite-positive declarations when explicitly supplied.</summary>
    /// <param name="value">The invalid physical-unit spelling.</param>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void RejectsInvalidExplicitUnits(string value)
    {
        Assert.NotEmpty(MeshCommand.Create().Parse(["dump", "model.ase", "--source-meters-per-unit", value]).Errors);
    }

    /// <summary>A terminal source rejection stays on stderr and retains its failure code when cancellation arrives during reporting.</summary>
    /// <param name="cancelDuringReport">Whether stderr requests cancellation after the operation has returned.</param>
    /// <returns>Completion after the production command reports an unrecognized input.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonModelKeepsStdoutEmptyAndChannelsBorrowed(bool cancelDuringReport)
    {
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "game", "models", "ordinary.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(input, "This is not a model.", token);
        using var output = new MemoryStream();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var error = cancelDuringReport
            ? new CancelingDumpDiagnosticWriter(cancellation)
            : new StringWriter(CultureInfo.InvariantCulture);

        var code = await ModelDumpCommand.ExecuteAsync(input, false, null, output, error, null, null,
            Path.Combine(directory.Root, "game"), cancellation.Token);

        Assert.Equal(1, code);
        Assert.Equal(cancelDuringReport, cancellation.IsCancellationRequested);
        Assert.Equal(0, output.Length);
        Assert.NotEmpty(error.ToString());
        Assert.True(output.CanWrite);
        output.WriteByte((byte)' ');
        await error.WriteAsync("still open".AsMemory(), token);
        Assert.Equal(input, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>Pre-cancellation leaves output untouched and preserves the standard canceled exit code.</summary>
    /// <returns>Completion after cancellation is observed before source mapping.</returns>
    [Fact]
    public async Task PreCanceledInvocationLeavesOutputOpenAndEmpty()
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();
        using var output = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var code = await ModelDumpCommand.ExecuteAsync("unused.ase", true, null, output, error, null, null,
            null, canceled.Token);

        Assert.Equal(130, code);
        Assert.Equal(0, output.Length);
        Assert.True(output.CanWrite);
        Assert.Empty(error.ToString());
    }

    /// <summary>Reads a typed option by its stable name without depending on display order.</summary>
    /// <typeparam name="T">The registered option type.</typeparam>
    /// <param name="parsed">The selected command parse.</param><param name="name">The option's stable name.</param>
    /// <returns>The parsed or default value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) => parsed.GetValue(
        parsed.CommandResult.Command.Options.OfType<Option<T>>().Single(option => option.Name == name));
}
