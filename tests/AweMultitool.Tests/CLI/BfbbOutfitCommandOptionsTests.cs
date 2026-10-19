// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.Tests.CLI;

/// <summary>Exercises actual model command parsing and the common immutable binder without file or decoder work.</summary>
public sealed class BfbbOutfitCommandOptionsTests
{
    /// <summary>Both public commands expose exact source/occurrence choices while retaining their existing JSON switch.</summary>
    [Theory]
    [InlineData("info")]
    [InlineData("convert")]
    public void ModelCommandsAcceptExplicitOutfitAndOccurrence(string name)
    {
        const string source = "./Models/People/sb/Outfit 4_Model.GR2";
        const string occurrence = "archive-entry:0042:ORIGINAL";
        var (command, parsed) = ParseModel(name, "--bfbb-outfit-source", source,
            "--bfbb-outfit-occurrence", occurrence, "--json");
        Assert.Empty(parsed.Errors);
        Assert.Equal(source, parsed.GetValue(Option<string>(command, "--bfbb-outfit-source")));
        Assert.Equal(occurrence, parsed.GetValue(Option<string>(command, "--bfbb-outfit-occurrence")));
        Assert.True(parsed.GetValue(Option<bool>(command, "--json")));
    }

    /// <summary>An occurrence without its source is a usage error in both commands, before any action or source opening.</summary>
    [Theory]
    [InlineData("info")]
    [InlineData("convert")]
    public void ModelCommandsRejectOrphanOccurrence(string name)
    {
        var (_, parsed) = ParseModel(name, "--bfbb-outfit-occurrence", "entry:2");
        Assert.Contains(parsed.Errors, static error =>
            error.Message == "--bfbb-outfit-occurrence requires --bfbb-outfit-source.");
    }

    /// <summary>New option validators tolerate incomplete parses and preserve ordinary missing-value errors.</summary>
    [Theory]
    [InlineData("--bfbb-outfit-source")]
    [InlineData("--bfbb-outfit-occurrence")]
    public void MissingValuesRemainUsageErrors(string option)
    {
        var (_, parsed) = ParseModel("info", option);
        Assert.NotEmpty(parsed.Errors);
    }

    /// <summary>Whitespace is not an explicit source path or valid exact occurrence token.</summary>
    [Theory]
    [InlineData("--bfbb-outfit-source")]
    [InlineData("--bfbb-outfit-occurrence")]
    public void BlankChoicesAreUsageErrors(string option)
    {
        var extras = option == "--bfbb-outfit-occurrence"
            ? new[] { "--bfbb-outfit-source", "./outfit.GR2", option, " " }
            : new[] { option, " " };
        var (_, parsed) = ParseModel("info", extras);
        Assert.Contains(parsed.Errors, error => error.Message.StartsWith(option + " requires a nonblank", StringComparison.Ordinal));
    }

    /// <summary>The one production binder retains independent animation and outfit identities without path rewriting.</summary>
    [Fact]
    public void CaptureKeepsIndependentAnimationAndOutfitChoices()
    {
        var command = new Command("binding");
        var binding = new GrannyModelCommandOptions(command);
        var parsed = command.Parse(["--granny-own-animation", "false", "--granny-animation-source", "./idle.GR2",
            "--granny-animation-occurrence", "clip:7", "--bfbb-outfit-source", "People/sb/Outfit4_Model.GR2",
            "--bfbb-outfit-occurrence", "outfit:0002"]);
        Assert.Empty(parsed.Errors);
        var captured = binding.Capture(parsed);
        Assert.Equal(5, captured.Count);
        Assert.Equal("false", captured[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./idle.GR2", captured[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("clip:7", captured[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal("People/sb/Outfit4_Model.GR2", captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal("outfit:0002", captured[GrannyModelSourceOptions.BfbbOutfitOccurrenceOption]);
    }

    /// <summary>Omitted choices produce the existing empty reader snapshot rather than a guessed default appearance.</summary>
    [Fact]
    public void OmittedChoicesRemainAbsent()
    {
        var command = new Command("binding");
        var binding = new GrannyModelCommandOptions(command);
        var parsed = command.Parse([]);
        Assert.Empty(parsed.Errors);
        Assert.Empty(binding.Capture(parsed));
    }

    /// <summary>Adding the outfit options does not drop an explicitly selected true or false own-animation value.</summary>
    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void AnimationOnlyCaptureKeepsExplicitChoice(string value)
    {
        var command = new Command("binding");
        var binding = new GrannyModelCommandOptions(command);
        var parsed = command.Parse(["--granny-own-animation", value]);
        Assert.Empty(parsed.Errors);
        var captured = binding.Capture(parsed);
        Assert.Single(captured);
        Assert.Equal(value, captured[GrannyModelSourceOptions.OwnAnimationOption]);
    }

    /// <summary>A subsequent parse and a caller's attempted mutation cannot redirect an already captured selection.</summary>
    [Fact]
    public void CapturedOutfitIsImmutableAndIndependentOfLaterParse()
    {
        var command = new Command("binding");
        var binding = new GrannyModelCommandOptions(command);
        var first = command.Parse(["--bfbb-outfit-source", "./first.GR2"]);
        var second = command.Parse(["--bfbb-outfit-source", "./second.GR2"]);
        Assert.Empty(first.Errors);
        Assert.Empty(second.Errors);
        var captured = binding.Capture(first);
        Assert.Equal("./second.GR2", binding.Capture(second)[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal("./first.GR2", captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        var mutable = Assert.IsAssignableFrom<IDictionary<string, string>>(captured);
        Assert.Throws<NotSupportedException>(() => mutable[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./replacement.GR2");
        Assert.Equal("./first.GR2", captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
    }

    /// <summary>Parses the actual public command with only its ordinary mandatory arguments, without invoking its action.</summary>
    private static (Command Command, ParseResult Parsed) ParseModel(string name, params string[] extras)
    {
        var command = name == "info" ? ModelInfoCommand.Create() : ModelConvertCommand.Create();
        var arguments = new List<string> { "base.GR2" };
        if (name == "convert") arguments.AddRange(["output.glb", "--source-meters-per-unit", "0.01"]);
        arguments.AddRange(extras);
        return (command, command.Parse(arguments.ToArray()));
    }

    /// <summary>Returns the exact typed option owned by the parsed public command.</summary>
    private static Option<T> Option<T>(Command command, string name) =>
        command.Options.OfType<Option<T>>().Single(option => option.Name == name);
}
