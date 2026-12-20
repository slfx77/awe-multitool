// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Level;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks cancellation and the existing direct-first companion lookup policy on isolated files.</summary>
public sealed class LevelSiblingDiscoveryTests
{
    /// <summary>A canceled search never reports a direct or nested match, nor a successful missing result.</summary>
    /// <param name="companionDirectory">The relative directory containing the match, or null when missing.</param>
    /// <param name="createSource">Whether the source directory exists before discovery.</param>
    [Theory]
    [InlineData("omt", true)]
    [InlineData("gam/nested", true)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public void PreCanceledLookupThrowsForExistingAndMissingInputs(string? companionDirectory, bool createSource)
    {
        using var directory = new ModelExportTestDirectory();
        var source = Path.Combine(directory.Root, "omt", "level.omt");
        if (createSource) Write(source);
        if (companionDirectory is not null)
            Write(Path.Combine(directory.Root, companionDirectory, "level.gam"));
        var cancellationToken = new CancellationToken(canceled: true);

        var failure = Assert.Throws<OperationCanceledException>(() =>
            LevelAssembler.FindSibling(source, "level.gam", cancellationToken));

        Assert.Equal(cancellationToken, failure.CancellationToken);
    }

    /// <summary>A concurrent fixture cannot supply the missing entity file between two capture passes.</summary>
    [Fact]
    public void ConcurrentOmtFixturesKeepCompanionSearchesSeparate()
    {
        using var capture = new OmtThumbnailFixture();
        using var other = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var source = Write(Path.Combine(capture.Root, "isolated.omt"));
        const string companion = "isolated.gam";

        Assert.Null(LevelAssembler.FindSibling(source, companion, token));
        Write(Path.Combine(other.Root, companion));
        Assert.Null(LevelAssembler.FindSibling(source, companion, token));
        var own = Write(Path.Combine(capture.Root, companion));
        Assert.Equal(own, LevelAssembler.FindSibling(source, companion, token));
    }

    /// <summary>The direct file wins; removing it exposes the original recursive, case-insensitive basename match.</summary>
    [Fact]
    public void DirectCompanionWinsBeforeNestedMatch()
    {
        using var directory = new ModelExportTestDirectory();
        var source = Write(Path.Combine(directory.Root, "omt", "level.omt"));
        var nested = Write(Path.Combine(directory.Root, "gam", "nested", "LeVeL.gam"));
        var direct = Write(Path.Combine(directory.Root, "omt", "level.gam"));

        Assert.Equal(direct, LevelAssembler.FindSibling(source, "level.gam", TestContext.Current.CancellationToken));

        File.Delete(direct);

        Assert.Equal(nested, LevelAssembler.FindSibling(source, "level.gam", TestContext.Current.CancellationToken));
    }

    /// <summary>An absent companion remains null both for an empty search and for a nonexistent search root.</summary>
    /// <param name="createSource">Whether enumeration can open its parent directory.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingCompanionStillReturnsNull(bool createSource)
    {
        using var directory = new ModelExportTestDirectory();
        var sourceRoot = createSource ? directory.Root : Path.Combine(directory.Root, "missing-root");
        var source = Path.Combine(sourceRoot, "omt", "level.omt");
        if (createSource) Write(source);

        Assert.Null(LevelAssembler.FindSibling(source, "missing.gam", TestContext.Current.CancellationToken));
    }

    /// <summary>Scenario discovery honors its supplied token before resolving an existing or missing entity file.</summary>
    /// <param name="createCompanion">Whether an otherwise valid same-stem pairing exists.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreCanceledScenarioDiscoveryThrows(bool createCompanion)
    {
        using var directory = new ModelExportTestDirectory();
        var source = Write(Path.Combine(directory.Root, "omt", "level.omt"));
        if (createCompanion) Write(Path.Combine(directory.Root, "omt", "level.gam"));
        var cancellationToken = new CancellationToken(canceled: true);

        var failure = Assert.Throws<OperationCanceledException>(() =>
            LevelAssembler.Scenarios(source, cancellationToken));

        Assert.Equal(cancellationToken, failure.CancellationToken);
    }

    /// <summary>Scenario selection preserves the supplied token when discovery is already canceled.</summary>
    [Fact]
    public void PreCanceledScenarioSelectionPreservesToken()
    {
        using var directory = new ModelExportTestDirectory();
        var source = Write(Path.Combine(directory.Root, "omt", "level.omt"));
        Write(Path.Combine(directory.Root, "omt", "level.gam"));
        var cancellationToken = new CancellationToken(canceled: true);

        var failure = Assert.Throws<OperationCanceledException>(() =>
            LevelAssembler.FindScenario(source, "level", cancellationToken));

        Assert.Equal(cancellationToken, failure.CancellationToken);
    }

    /// <summary>Creates an empty fixture file whose contents discovery never needs to read.</summary>
    /// <param name="path">The exact path beneath the test's owned temporary directory.</param>
    /// <returns>The created fixture path.</returns>
    private static string Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
        return path;
    }
}
