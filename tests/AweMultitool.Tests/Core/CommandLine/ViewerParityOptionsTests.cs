using AweMultitool.Core.CommandLine;

namespace AweMultitool.Tests.Core.CommandLine;

/// <summary>Preserves existing command routing while requiring an explicit native diagnostic invocation.</summary>
public sealed class ViewerParityOptionsTests
{
    /// <summary>OMT fixtures select a chunk explicitly; model kits never collapse into a guessed whole scene.</summary>
    [Fact]
    public void OmtRequiresAnExplicitShape()
    {
        var options = ViewerParityOptions.Parse(
            ["--viewer-parity", "kit.omt", "--report", "fresh.jsonl", "--shape-id", "42"]);
        Assert.Equal(42, options.ShapeId);
        Assert.False(options.AnimateOwnAnimation);
        Assert.Null(options.AnimationPath);
        Assert.Null(options.LevelOptions);
        Assert.Null(options.ScenarioName);
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "kit.omt", "--report", "fresh.jsonl"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "kit.omt", "--report", "fresh.jsonl", "--animate"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "kit.omt", "--report", "fresh.jsonl", "--shape-id", "unknown"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "kit.ase", "--report", "fresh.jsonl", "--shape-id", "42"]));
    }

    /// <summary>Valid options bind absolute source and report paths without touching the filesystem.</summary>
    [Fact]
    public void ExplicitRouteNormalizesPaths()
    {
        var options = ViewerParityOptions.Parse(["--viewer-parity", "fixture.ASE", "--report", "fresh.jsonl"]);
        Assert.Equal(Path.GetFullPath("fixture.ASE"), options.SourcePath);
        Assert.Equal(Path.GetFullPath("fresh.jsonl"), options.ReportPath);
        Assert.True(Program.IsCliMode(["capture", "fixture.ASE"]));
        Assert.True(Program.IsCliMode(["ase", "fixture.ASE"]));
    }

    /// <summary>GLB diagnostics enter the existing independent Models opening path without inventing source assembly options.</summary>
    /// <param name="source">A case-insensitive direct GLB path.</param>
    [Theory]
    [InlineData("fixture.glb")]
    [InlineData("fixture.GLB")]
    public void DirectGlbSelectsModelsWithEmbeddedAnimation(string source)
    {
        var options = ViewerParityOptions.Parse(["--viewer-parity", source, "--report", "fresh.jsonl"]);
        Assert.Equal(Path.GetFullPath(source), options.SourcePath);
        Assert.Equal(Path.GetFullPath("fresh.jsonl"), options.ReportPath);
        Assert.False(options.AnimateOwnAnimation);
        Assert.Null(options.AnimationPath);
        Assert.Null(options.ShapeId);
        Assert.Null(options.LevelOptions);
        Assert.Null(options.ScenarioName);
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(["--viewer-parity", source, "--report", source]));
    }

    /// <summary>GLB diagnostics reject every game-specific option instead of discarding it before native adoption.</summary>
    /// <param name="option">An inapplicable source-selection or assembly option.</param>
    /// <param name="value">An optional value supplied with that option.</param>
    [Theory]
    [InlineData("--animate", null)]
    [InlineData("--animation", "clip.gr2")]
    [InlineData("--shape-id", "0")]
    [InlineData("--levels", null)]
    [InlineData("--scenario", "level1")]
    [InlineData("--collision", null)]
    [InlineData("--no-entities", null)]
    [InlineData("--no-sky", null)]
    [InlineData("--icons", null)]
    [InlineData("--story", "0")]
    [InlineData("--unknown", null)]
    public void DirectGlbRejectsGameSourceOptions(string option, string? value)
    {
        string[] arguments = value is null
            ? ["--viewer-parity", "fixture.glb", "--report", "fresh.jsonl", option]
            : ["--viewer-parity", "fixture.glb", "--report", "fresh.jsonl", option, value];
        Assert.Contains("GLB", Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(arguments)).Message,
            StringComparison.Ordinal);
    }

    /// <summary>Granny animation selection remains explicit and normalizes only the supplied clip.</summary>
    [Fact]
    public void GrannyAnimationOptionsAreExplicit()
    {
        var still = ViewerParityOptions.Parse(["--viewer-parity", "model.grn", "--report", "still.jsonl"]);
        Assert.False(still.AnimateOwnAnimation);
        Assert.Null(still.AnimationPath);
        var own = ViewerParityOptions.Parse(["--viewer-parity", "model.grn", "--report", "own.jsonl", "--animate"]);
        Assert.True(own.AnimateOwnAnimation);
        Assert.Null(own.AnimationPath);
        var paired = ViewerParityOptions.Parse(["--viewer-parity", "model.gr2", "--report", "paired.jsonl", "--animation", "chosen.gr2"]);
        Assert.False(paired.AnimateOwnAnimation);
        Assert.Equal(Path.GetFullPath("chosen.gr2"), paired.AnimationPath);
    }

    /// <summary>New animation options cannot overwrite source data or silently change ASE source selection.</summary>
    [Fact]
    public void ConflictingOrDestructiveAnimationOptionsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "model.gr2", "--report", "chosen.gr2", "--animation", "chosen.gr2"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "model.ase", "--report", "fresh.jsonl", "--animate"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "model.grn", "--report", "fresh.jsonl", "--animate", "--animation", "clip.gr2"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "model.gr2", "--report", "fresh.jsonl", "--animation", ""]));
    }

    /// <summary>Malformed routes cannot accidentally become ordinary startup sources or overwrite inputs.</summary>
    [Theory]
    [InlineData("fixture.nif", "--report", "fresh.jsonl")]
    [InlineData("fixture.ase", "--output", "fresh.jsonl")]
    [InlineData("fixture.ase", "--report", "fixture.ase")]
    [InlineData("", "--report", "fresh.jsonl")]
    public void InvalidOptionsAreRejected(string source, string option, string report) =>
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(["--viewer-parity", source, option, report]));

    /// <summary>Options must be complete and cannot silently ignore unknown switches.</summary>
    [Fact]
    public void MissingAndAdditionalArgumentsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(["--viewer-parity", "fixture.ase"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "fixture.ase", "--report", "fresh.jsonl", "--unknown"]));
    }

    /// <summary>Choosing Levels changes only the destination; ordinary assembly defaults remain intact.</summary>
    [Fact]
    public void LevelsKeepsOrdinaryAssemblyDefaults()
    {
        var options = ViewerParityOptions.Parse(["--viewer-parity", "level.OMT", "--report", "fresh.jsonl", "--levels"]);
        Assert.NotNull(options.LevelOptions);
        var layers = options.LevelOptions;
        Assert.True(layers.IncludeSprites);
        Assert.True(layers.IncludeEntityMeshes);
        Assert.True(layers.IncludeSky);
        Assert.False(layers.IncludeCollision);
        Assert.False(layers.IncludeEditorIcons);
        Assert.Null(layers.StoryProgress);
        Assert.Null(options.ShapeId);
        Assert.Null(options.ScenarioName);
        Assert.False(options.AnimateOwnAnimation);
        Assert.Null(options.AnimationPath);
    }

    /// <summary>Explicit scenario and layer switches retain their exact meaning regardless of tail-option order.</summary>
    [Fact]
    public void LevelsRetainsExplicitScenarioAndLayerSelection()
    {
        var options = ViewerParityOptions.Parse(
            ["--viewer-parity", "level.omt", "--report", "fresh.jsonl", "--scenario", "Level5d.gam",
                "--no-sky", "--levels", "--collision", "--no-entities", "--icons", "--story", "0"]);
        Assert.NotNull(options.LevelOptions);
        var layers = options.LevelOptions;
        Assert.Equal("Level5d.gam", options.ScenarioName);
        Assert.Null(options.ShapeId);
        Assert.False(layers.IncludeSprites);
        Assert.False(layers.IncludeEntityMeshes);
        Assert.False(layers.IncludeSky);
        Assert.True(layers.IncludeCollision);
        Assert.True(layers.IncludeEditorIcons);
        Assert.Equal(0, layers.StoryProgress);
    }

    /// <summary>Props in Levels keep their exact numeric selection and permit only their applicable collision override.</summary>
    [Fact]
    public void LevelsPropSelectionRemainsDistinctFromModelSelection()
    {
        var options = ViewerParityOptions.Parse(
            ["--viewer-parity", "props.omt", "--report", "fresh.jsonl", "--levels", "--shape-id", "2", "--collision"]);
        Assert.Equal(2, options.ShapeId);
        Assert.NotNull(options.LevelOptions);
        Assert.True(options.LevelOptions.IncludeCollision);
        Assert.Null(options.ScenarioName);
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "props.omt", "--report", "fresh.jsonl", "--levels", "--shape-id", "2", "--scenario", "level"]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "props.omt", "--report", "fresh.jsonl", "--levels", "--shape-id", "2", "--story", "10"]));
        foreach (var layer in new[] { "--no-entities", "--no-sky", "--icons" })
            Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
                ["--viewer-parity", "props.omt", "--report", "fresh.jsonl", "--levels", "--shape-id", "2", layer]));
    }

    /// <summary>Bad values, duplicate switches and unknown flags cannot silently alter the Levels selection.</summary>
    /// <param name="option">The option under validation.</param>
    /// <param name="value">Its malformed value or duplicate flag.</param>
    [Theory]
    [InlineData("--story", "-1")]
    [InlineData("--story", "551")]
    [InlineData("--story", "1.5")]
    [InlineData("--shape-id", "-1")]
    [InlineData("--shape-id", "2147483648")]
    [InlineData("--scenario", " ")]
    [InlineData("--scenario", "--icons")]
    [InlineData("--no-sky", "--no-sky")]
    [InlineData("--levels", "--levels")]
    [InlineData("--unknown", "value")]
    [InlineData("--animation", "clip.gr2")]
    public void InvalidLevelsOptionsAreRejected(string option, string value) =>
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "level.omt", "--report", "fresh.jsonl", "--levels", option, value]));

    /// <summary>Value-bearing switches require exactly one value and cannot appear twice.</summary>
    /// <param name="option">The value-bearing Levels option.</param>
    [Theory]
    [InlineData("--story")]
    [InlineData("--shape-id")]
    [InlineData("--scenario")]
    public void MissingAndDuplicateLevelsValuesAreRejected(string option)
    {
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "level.omt", "--report", "fresh.jsonl", "--levels", option]));
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", "level.omt", "--report", "fresh.jsonl", "--levels", option, "1", option, "2"]));
    }

    /// <summary>Levels flags never change the established standalone model route.</summary>
    /// <param name="source">A supported model source that is not an OMT container.</param>
    [Theory]
    [InlineData("model.ase")]
    [InlineData("model.grn")]
    [InlineData("model.gr2")]
    [InlineData("model.glb")]
    public void LevelsRequiresAnOmtContainer(string source) =>
        Assert.Throws<ArgumentException>(() => ViewerParityOptions.Parse(
            ["--viewer-parity", source, "--report", "fresh.jsonl", "--levels"]));
}
