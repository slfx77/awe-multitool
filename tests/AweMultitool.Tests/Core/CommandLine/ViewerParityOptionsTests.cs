using AweMultitool.Core.CommandLine;

namespace AweMultitool.Tests.Core.CommandLine;

/// <summary>Preserves existing command routing while requiring an explicit native diagnostic invocation.</summary>
public sealed class ViewerParityOptionsTests
{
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
