using AweMultitool.Core.Formats.Granny;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class GrannyTextureLibraryTests
{
    [Theory]
    [InlineData(@"D:\Art\Characters\SpongeBob.tga", "SpongeBob")]
    [InlineData("/opt/art/Characters/SpongeBob.tga", "SpongeBob")]
    [InlineData(@"mixed/path\SpongeBob.tga", "SpongeBob")]
    [InlineData("SpongeBob.tga", "SpongeBob")]
    public void ArtistTextureStemAcceptsEitherPathSeparator(string path, string expected)
    {
        Assert.Equal(expected, GrannyTextureLibrary.SourceStem(path));
    }
}
