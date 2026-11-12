using System.Text.RegularExpressions;
using AweMultitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Protects natural canvas ordering and its legacy boundary behavior.</summary>
public sealed class CanvasNameOrderingTests
{
    /// <summary>Preserves the numeric key, including overflow, Unicode and newline edge cases.</summary>
    [Theory]
    [InlineData("", "", -1L)]
    [InlineData("collect", "collect", -1L)]
    [InlineData("collect01", "collect", 1L)]
    [InlineData("collect31", "collect", 31L)]
    [InlineData("1600", "", 1600L)]
    [InlineData("16a", "16a", -1L)]
    [InlineData("frame-12", "frame-", 12L)]
    [InlineData("frame12x", "frame12x", -1L)]
    [InlineData("x9223372036854775807", "x", long.MaxValue)]
    [InlineData("x9223372036854775808", "x9223372036854775808", -1L)]
    [InlineData("x\u0661\u0662", "x\u0661\u0662", -1L)]
    [InlineData("x\u066112", "x\u066112", -1L)]
    [InlineData("frame12\n", "frame", 12L)]
    [InlineData("frame\n12", "frame\n12", -1L)]
    [InlineData("frame12\n\n", "frame12\n\n", -1L)]
    [InlineData("frame12\r\n", "frame12\r\n", -1L)]
    [InlineData("frame\r12", "frame\r", 12L)]
    public void SplitRetainsSortKey(string name, string stem, long number)
    {
        Assert.Equal((stem, number), CanvasNameOrdering.SplitTrailingNumber(name));
    }

    /// <summary>Compares short mixed names with the former expression, using a bounded test-only oracle.</summary>
    [Fact]
    public void MixedNamesMatchLegacyExpression()
    {
        var legacy = new Regex(@"^(.*?)(\d+)$", RegexOptions.None, TimeSpan.FromSeconds(1));
        string[] atoms = ["a", "0", "1", "\u0661", "\n", "\r"];
        foreach (var first in atoms)
        {
            foreach (var second in atoms)
            {
                foreach (var third in atoms)
                {
                    foreach (var fourth in atoms)
                    {
                        var name = first + second + third + fourth;
                        var match = legacy.Match(name);
                        var expected = match.Success && long.TryParse(match.Groups[2].Value, out var number)
                            ? (match.Groups[1].Value, number)
                            : (name, -1L);
                        Assert.Equal(expected, CanvasNameOrdering.SplitTrailingNumber(name));
                    }
                }
            }
        }
    }

    /// <summary>Handles long source names and overflowing digit runs without backtracking or timeout exceptions.</summary>
    [Fact]
    public void LongSourceNamesKeepTheirKeys()
    {
        var digits = new string('1', 131072);
        var noSuffix = digits + "x";
        var prefix = new string('a', 131072);
        Assert.Equal((noSuffix, -1L), CanvasNameOrdering.SplitTrailingNumber(noSuffix));
        Assert.Equal((digits, -1L), CanvasNameOrdering.SplitTrailingNumber(digits));
        Assert.Equal((prefix, 12L), CanvasNameOrdering.SplitTrailingNumber(prefix + "12"));
    }
}
