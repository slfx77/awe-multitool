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

    /// <summary>Reads a typed option by its primary name or alias in the selected command.</summary>
    /// <typeparam name="T">The registered option value type.</typeparam>
    /// <param name="parsed">The successful parse whose command owns the option.</param>
    /// <param name="name">The option spelling used by the test.</param>
    /// <returns>The parsed or default option value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) => parsed.GetValue(
        parsed.CommandResult.Command.Options.OfType<Option<T>>().Single(option =>
            option.Name == name || option.Aliases.Contains(name, StringComparer.Ordinal)));
}
