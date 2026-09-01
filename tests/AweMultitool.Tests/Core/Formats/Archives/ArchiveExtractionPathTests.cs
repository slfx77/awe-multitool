using AweMultitool.Core.Formats.Archives;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Archives;

public sealed class ArchiveExtractionPathTests
{
    [Theory]
    [InlineData(@"..\CON\bad?.wav", "_CON/bad_.wav")]
    [InlineData("./voices/trailing. ", "voices/trailing")]
    [InlineData("bad<name>|tone*", "bad_name__tone_")]
    public void CanonicalRelativePathUsesTheWindowsPortableSupersetOnEveryHost(
        string source, string expected)
    {
        Assert.Equal(expected, ArchiveExtractionPath.CanonicalRelativePath(source));
    }

    [Fact]
    public void ResolveUsesTheSameCanonicalIdentityThatPlannersCanReserve()
    {
        var root = Path.GetFullPath(Path.Combine("output", "portable"));
        var source = @"voices\CON\bad?.wav";

        Assert.Equal(
            Path.Combine(root, "voices", "_CON", "bad_.wav"),
            ArchiveExtractionPath.Resolve(root, source));
    }
}
