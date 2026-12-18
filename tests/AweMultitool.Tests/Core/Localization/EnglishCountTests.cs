using AweMultitool.Core.Localization;

namespace AweMultitool.Tests.Core.Localization;

/// <summary>Checks that a count is written out with the singular for exactly one.</summary>
public sealed class EnglishCountTests
{
    [Theory]
    [InlineData(0, "0 lines")]
    [InlineData(1, "1 line")]
    [InlineData(2, "2 lines")]
    [InlineData(1234567, "1234567 lines")]
    [InlineData(-1, "-1 lines")]
    public void OnlyACountOfOneTakesTheSingular(long count, string expected)
    {
        Assert.Equal(expected, EnglishCount.Of(count, "line", "lines"));
    }

    [Fact]
    public void TheWordsMayCarryTheirVerb()
    {
        Assert.Equal("1 line consumes", EnglishCount.Of(1, "line consumes", "lines consume"));
        Assert.Equal("3 lines consume", EnglishCount.Of(3, "line consumes", "lines consume"));
    }
}
