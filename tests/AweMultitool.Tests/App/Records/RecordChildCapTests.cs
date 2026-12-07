using System.Globalization;
using AweMultitool.Records;

namespace AweMultitool.Tests.App.Records;

/// <summary>Checks the arithmetic and wording of the cap on the rows drawn under one expandable record row.</summary>
public sealed class RecordChildCapTests
{
    /// <summary>Lists up to the cap are drawn whole; longer lists are cut at exactly 1,000 rows.</summary>
    /// <param name="total">The number of children the row has.</param>
    /// <param name="rendered">The number of child rows drawn.</param>
    /// <param name="remaining">The number of children the final row accounts for.</param>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(999, 999, 0)]
    [InlineData(1000, 1000, 0)]
    [InlineData(1001, 1000, 1)]
    [InlineData(2500, 1000, 1500)]
    [InlineData(int.MaxValue, 1000, int.MaxValue - 1000)]
    public void TheFirstThousandChildrenAreDrawn(int total, int rendered, int remaining)
    {
        Assert.Equal(rendered, RecordChildCap.Rendered(total));
        Assert.Equal(remaining, RecordChildCap.Remaining(total));
        Assert.Equal(total, RecordChildCap.Rendered(total) + RecordChildCap.Remaining(total));
    }

    /// <summary>The cap is the stated 1,000 rows.</summary>
    [Fact]
    public void TheCapIsOneThousandRows()
    {
        Assert.Equal(1000, RecordChildCap.MaximumRendered);
    }

    /// <summary>A negative child count is a caller error for every calculation, not a silently empty list.</summary>
    [Fact]
    public void NegativeTotalsAreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordChildCap.Rendered(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordChildCap.Remaining(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RecordChildCap.Describe(null, -1, CultureInfo.InvariantCulture));
    }

    /// <summary>Without a host format the final row states both numbers in the built-in English sentence.</summary>
    /// <param name="format">A missing or blank host format.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingHostFormatUsesTheBuiltInSentence(string? format)
    {
        Assert.Equal("… and 1,500 more (showing first 1,000)",
            RecordChildCap.Describe(format, 2500, CultureInfo.InvariantCulture));
    }

    /// <summary>A host format receives the rows not drawn as {0} and the rows drawn as {1}, in the host's number format.</summary>
    [Fact]
    public void HostFormatReceivesRemainingThenRendered()
    {
        var numbers = new NumberFormatInfo { NumberGroupSeparator = "'" };

        Assert.Equal("left 1'500, shown 1'000",
            RecordChildCap.Describe("left {0:N0}, shown {1:N0}", 2500, numbers));
        Assert.Equal("shown 1000 of which 1 hidden",
            RecordChildCap.Describe("shown {1} of which {0} hidden", 1001, numbers));
    }

    /// <summary>A translated format with a broken placeholder falls back to the built-in sentence and does not throw.</summary>
    /// <param name="format">A composite format the runtime rejects.</param>
    [Theory]
    [InlineData("{0")]
    [InlineData("{2} more")]
    [InlineData("{0:N0} more }")]
    public void BrokenHostFormatFallsBackToTheBuiltInSentence(string format)
    {
        Assert.Equal("… and 1 more (showing first 1,000)",
            RecordChildCap.Describe(format, 1001, CultureInfo.InvariantCulture));
    }
}
