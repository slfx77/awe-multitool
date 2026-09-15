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
    [InlineData("fixture.glb", "--report", "fresh.jsonl")]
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
}
