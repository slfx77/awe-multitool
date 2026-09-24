// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using AweMultitool.CLI;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks the new model routes without running readers, writers or external processes.</summary>
public sealed class ModelCommandParsingTests
{
    /// <summary>Both model routes accept an exact OMT occurrence without changing their existing positional arguments.</summary>
    [Fact]
    public void OmtShapeSelectionIsOptionalAndNonnegative()
    {
        var command = MeshCommand.Create();
        var info = command.Parse(["info", "container.omt", "--omt-shape-ordinal", "0"]);
        var convert = command.Parse(["convert", "container.omt", "selected.glb", "--source-meters-per-unit", "1",
            "--omt-shape-ordinal", "17"]);
        Assert.Empty(info.Errors); Assert.Empty(convert.Errors);
        Assert.Equal(0, Value<int?>(info, "--omt-shape-ordinal"));
        Assert.Equal(17, Value<int?>(convert, "--omt-shape-ordinal"));
        Assert.NotEmpty(command.Parse(["info", "container.omt", "--omt-shape-ordinal", "-1"]).Errors);
        Assert.NotEmpty(command.Parse(["info", "container.omt", "--omt-shape-ordinal", "name"]).Errors);
        Assert.Null(Value<int?>(command.Parse(["info", "container.omt"]), "--omt-shape-ordinal"));
    }

    /// <summary>Inspection is routed below mesh, permits unknown units and accepts machine and detailed output.</summary>
    [Fact]
    public void InfoRoutesWithOptionalUnitsAndOutputFlags()
    {
        var parsed = Program.BuildRootCommand().Parse(["mesh", "info", "model.ase", "--json", "-v"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("info", parsed.CommandResult.Command.Name);
        Assert.True(Value<bool>(parsed, "--json"));
        Assert.True(Value<bool>(parsed, "--verbose"));
        Assert.Null(Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.Null(Value<string>(parsed, "--source-root"));
        Assert.True(Program.IsCliMode(["mesh", "info", "model.ase"]));
    }

    /// <summary>Conversion uses the positional exact path and preserves the shared GLB, scale and overwrite defaults.</summary>
    [Fact]
    public void ConvertUsesPositionalOutputAndConservativeDefaults()
    {
        var parsed = Program.BuildRootCommand().Parse(
            ["mesh", "convert", "model.ase", "chosen.GLB", "--source-meters-per-unit", "0.01"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("convert", parsed.CommandResult.Command.Name);
        Assert.Equal("chosen.GLB", parsed.GetValue<string>("output_path"));
        Assert.Equal("glb", Value<string>(parsed, "--format"));
        Assert.Equal(1d, Value<double>(parsed, "--scale"));
        Assert.Equal(0.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.False(Value<bool>(parsed, "--overwrite"));
        Assert.Null(Value<string>(parsed, "--source-root"));
        Assert.False(Value<bool>(parsed, "--json"));
        Assert.Null(Value<string>(parsed, "--report"));
    }

    /// <summary>JSON stdout and file reporting remain independent of each other and model writer options.</summary>
    /// <param name="json">Whether the detailed report replaces stdout text.</param>
    /// <param name="fileReport">Whether to request an independent report file.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ConvertAcceptsIndependentJsonAndFileReports(bool json, bool fileReport)
    {
        const string reportPath = "reports/model run.json";
        var arguments = new List<string> { "mesh", "convert", "models/model.gr2", "chosen.glb",
            "--source-meters-per-unit", "0.01", "--source-root", "model sources",
            "--granny-own-animation", "false", "--granny-animation-source", "./clips/Idle.gr2",
            "--granny-animation-occurrence", "clip-entry-17", "--overwrite", "--scale", "2" };
        if (json) arguments.Add("--json");
        if (fileReport) arguments.AddRange(["--report", reportPath]);

        var parsed = Program.BuildRootCommand().Parse(arguments.ToArray());

        Assert.Empty(parsed.Errors);
        Assert.Equal(json, Value<bool>(parsed, "--json"));
        Assert.Equal(fileReport ? reportPath : null, Value<string>(parsed, "--report"));
        Assert.Equal("models/model.gr2", parsed.GetValue<string>("input"));
        Assert.Equal("chosen.glb", parsed.GetValue<string>("output_path"));
        Assert.Equal("model sources", Value<string>(parsed, "--source-root"));
        Assert.Equal(0.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.Equal("glb", Value<string>(parsed, "--format"));
        Assert.Equal(2d, Value<double>(parsed, "--scale"));
        Assert.True(Value<bool>(parsed, "--overwrite"));
        Assert.False(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Equal("./clips/Idle.gr2", Value<string>(parsed, "--granny-animation-source"));
        Assert.Equal("clip-entry-17", Value<string>(parsed, "--granny-animation-occurrence"));
    }

    /// <summary>A named report requires its own path without consuming the JSON stdout flag.</summary>
    [Fact]
    public void MissingConversionReportPathIsAUsageError()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "chosen.glb", "--source-meters-per-unit", "1",
            "--report"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "chosen.glb", "--source-meters-per-unit", "1",
            "--report", "--json"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "chosen.glb", "--source-meters-per-unit", "1",
            "--report=--json"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "chosen.glb", "--source-meters-per-unit", "1",
            "--report", "--source-root"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.grn", "chosen.glb", "--source-meters-per-unit", "1",
            "--report", "--granny-animation-source"]).Errors);
        var literal = command.Parse(["convert", "model.ase", "chosen.glb", "--source-meters-per-unit", "1",
            "--report", "./--json"]);
        Assert.Empty(literal.Errors);
        Assert.Equal("./--json", Value<string>(literal, "--report"));
        Assert.False(Value<bool>(literal, "--json"));
    }

    /// <summary>The Blender writer, unit declaration, scale and overwrite flag remain distinct workflow inputs.</summary>
    [Fact]
    public void ConvertAcceptsExplicitWriterScaleAndOverwrite()
    {
        var parsed = MeshCommand.Create().Parse(["convert", "model.ase", "exports", "--format", "blend",
            "--scale", "2.5", "--overwrite", "--source-meters-per-unit", "1e-2"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("blend", Value<string>(parsed, "--format"));
        Assert.Equal(2.5, Value<double>(parsed, "--scale"));
        Assert.Equal(0.01, Value<double?>(parsed, "--source-meters-per-unit"));
        Assert.True(Value<bool>(parsed, "--overwrite"));
    }

    /// <summary>Both model routes retain an explicit companion root independently of the selected input and output.</summary>
    [Fact]
    public void ExplicitSourceRootDoesNotReplaceTheSelectedModel()
    {
        const string sourceRoot = "game fixtures/pack";
        const string sourceModel = "game fixtures/pack/models/model.gr2";
        var command = MeshCommand.Create();
        var info = command.Parse(["info", sourceModel, "--source-root", sourceRoot, "--json", "--verbose",
            "--granny-own-animation", "false", "--granny-animation-source", "./motions/idle.gr2",
            "--granny-animation-occurrence", "clip-entry-17"]);
        var convert = command.Parse(["convert", sourceModel, "chosen.glb", "--source-meters-per-unit", "1",
            "--source-root", sourceRoot, "--granny-animation-source", "./motions/idle.gr2"]);
        Assert.Empty(info.Errors);
        Assert.Empty(convert.Errors);
        Assert.Equal(sourceRoot, Value<string>(info, "--source-root"));
        Assert.Equal(sourceModel, info.GetValue<string>("input"));
        Assert.True(Value<bool>(info, "--json"));
        Assert.True(Value<bool>(info, "--verbose"));
        Assert.Null(Value<double?>(info, "--source-meters-per-unit"));
        Assert.False(Value<bool?>(info, "--granny-own-animation"));
        Assert.Equal("./motions/idle.gr2", Value<string>(info, "--granny-animation-source"));
        Assert.Equal("clip-entry-17", Value<string>(info, "--granny-animation-occurrence"));
        Assert.Equal(sourceRoot, Value<string>(convert, "--source-root"));
        Assert.Equal(sourceModel, convert.GetValue<string>("input"));
        Assert.Equal("chosen.glb", convert.GetValue<string>("output_path"));
        Assert.Equal("./motions/idle.gr2", Value<string>(convert, "--granny-animation-source"));
        Assert.Equal("glb", Value<string>(convert, "--format"));
        Assert.False(Value<bool>(convert, "--overwrite"));
    }

    /// <summary>A supplied root option requires a folder argument without changing omission defaults.</summary>
    [Fact]
    public void MissingSourceRootValueIsAUsageError()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["info", "model.ase", "--source-root"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.gr2", "chosen.glb", "--source-meters-per-unit", "1",
            "--source-root"]).Errors);
    }

    /// <summary>Both Granny routes default to bind pose without inserting reader options into existing calls.</summary>
    /// <param name="route">The model inspection or conversion command.</param>
    [Theory]
    [InlineData("info")]
    [InlineData("convert")]
    public void GrannyOptionsAreAbsentByDefault(string route)
    {
        var parsed = MeshCommand.Create().Parse(GrannyArguments(route));
        Assert.Empty(parsed.Errors);
        Assert.Null(Value<bool?>(parsed, "--granny-own-animation"));
        Assert.Null(Value<string>(parsed, "--granny-animation-source"));
        Assert.Null(Value<string>(parsed, "--granny-animation-occurrence"));
        if (route == "convert") Assert.Equal("glb", Value<string>(parsed, "--format"));
        else Assert.Null(Value<double?>(parsed, "--source-meters-per-unit"));
    }

    /// <summary>Explicit own-clip choices retain both true and false rather than silently omitting a false value.</summary>
    /// <param name="route">The model inspection or conversion command.</param>
    /// <param name="text">The stable Boolean option spelling.</param><param name="expected">The explicit selection.</param>
    [Theory]
    [InlineData("info", "true", true)]
    [InlineData("info", "false", false)]
    [InlineData("convert", "true", true)]
    [InlineData("convert", "false", false)]
    public void GrannyOwnAnimationIsExplicit(string route, string text, bool expected)
    {
        var parsed = MeshCommand.Create().Parse(GrannyArguments(route, "--granny-own-animation", text));
        Assert.Empty(parsed.Errors);
        Assert.Equal(expected, Value<bool?>(parsed, "--granny-own-animation"));
    }

    /// <summary>The command retains source-relative animation paths and exact occurrence tokens without rewriting them.</summary>
    /// <param name="route">The model inspection or conversion command.</param>
    [Theory]
    [InlineData("info")]
    [InlineData("convert")]
    public void GrannyClipAndOccurrenceRemainExact(string route)
    {
        var parsed = MeshCommand.Create().Parse(GrannyArguments(route,
            "--granny-own-animation", "false", "--granny-animation-source", "./motions/Idle.gr2",
            "--granny-animation-occurrence", "archive-entry-17"));
        Assert.Empty(parsed.Errors);
        Assert.Equal("./motions/Idle.gr2", Value<string>(parsed, "--granny-animation-source"));
        Assert.Equal("archive-entry-17", Value<string>(parsed, "--granny-animation-occurrence"));
        Assert.False(Value<bool?>(parsed, "--granny-own-animation"));
    }

    /// <summary>Conflicting selections and incomplete animation choices cannot execute either model route.</summary>
    /// <param name="route">The model inspection or conversion command.</param>
    [Theory]
    [InlineData("info")]
    [InlineData("convert")]
    public void InvalidGrannySelectionsAreUsageErrors(string route)
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(GrannyArguments(route, "--granny-own-animation")).Errors);
        Assert.NotEmpty(command.Parse(GrannyArguments(route, "--granny-own-animation", "sometimes")).Errors);
        Assert.NotEmpty(command.Parse(GrannyArguments(route,
            "--granny-own-animation", "true", "--granny-animation-source", "idle.grn")).Errors);
        Assert.NotEmpty(command.Parse(GrannyArguments(route, "--granny-animation-occurrence", "entry-7")).Errors);
        Assert.NotEmpty(command.Parse(GrannyArguments(route, "--granny-animation-source")).Errors);
        Assert.NotEmpty(command.Parse(GrannyArguments(route,
            "--granny-animation-source", "idle.grn", "--granny-animation-occurrence")).Errors);
    }

    /// <summary>Missing required declarations, inputs, output paths and unsupported writer names cannot execute.</summary>
    [Fact]
    public void IncompleteOrUnsupportedInvocationsAreUsageErrors()
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["info"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "exports"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "--source-meters-per-unit", "1"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "exports", "--source-meters-per-unit"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "exports", "--source-meters-per-unit", "1", "--format", "obj"]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "exports", "--source-meters-per-unit", "1", "--scale"]).Errors);
    }

    /// <summary>Unit declarations and post-conversion scale reject nonpositive, nonfinite and localized numbers.</summary>
    /// <param name="number">The invalid numeric spelling supplied to each independent option.</param>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e999")]
    [InlineData("0,25")]
    public void NumericOptionsRejectInvalidValues(string number)
    {
        var command = MeshCommand.Create();
        Assert.NotEmpty(command.Parse(["info", "model.ase", "--source-meters-per-unit", number]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "exports", "--source-meters-per-unit", number]).Errors);
        Assert.NotEmpty(command.Parse(["convert", "model.ase", "exports", "--source-meters-per-unit", "1", "--scale", number]).Errors);
    }

    /// <summary>Existing OMT positional options and the separate ASE command retain their registrations.</summary>
    [Fact]
    public void LegacyMeshAndAseCommandsRemainAvailable()
    {
        var root = Program.BuildRootCommand();
        var parsed = root.Parse(["mesh", "level.omt", "-o", "TestOutput", "-s", "-c", "--no-entities",
            "--icons", "--scenario", "Level5d", "-v"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("mesh", parsed.CommandResult.Command.Name);
        Assert.Equal("TestOutput", Value<string>(parsed, "--output"));
        Assert.True(Value<bool>(parsed, "--split"));
        Assert.True(Value<bool>(parsed, "--collision"));
        Assert.True(Value<bool>(parsed, "--no-entities"));
        Assert.True(Value<bool>(parsed, "--icons"));
        Assert.Equal("Level5d", Value<string>(parsed, "--scenario"));
        Assert.True(Value<bool>(parsed, "--verbose"));
        Assert.Contains(root.Subcommands, command => command.Name == "ase");
    }

    /// <summary>Supplies each route's required arguments while preserving inspection's unknown-unit default.</summary>
    /// <param name="route">The model inspection or conversion command.</param>
    /// <param name="options">The explicit animation arguments under test.</param>
    /// <returns>A complete invocation that performs parsing only.</returns>
    private static string[] GrannyArguments(string route, params string[] options) => route == "info"
        ? ["info", "model.grn", .. options]
        : ["convert", "model.grn", "exports", "--source-meters-per-unit", "1", .. options];

    /// <summary>Reads a typed option by its primary name or alias in the selected command.</summary>
    /// <typeparam name="T">The registered option value type.</typeparam>
    /// <param name="parsed">The successful parse whose command owns the option.</param>
    /// <param name="name">The option spelling used by the test.</param>
    /// <returns>The parsed or default option value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) => parsed.GetValue(
        parsed.CommandResult.Command.Options.OfType<Option<T>>().Single(option =>
            option.Name == name || option.Aliases.Contains(name, StringComparer.Ordinal)));
}
