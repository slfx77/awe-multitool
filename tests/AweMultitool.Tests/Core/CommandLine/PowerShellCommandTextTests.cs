using AweMultitool.Core.CommandLine;

namespace AweMultitool.Tests.Core.CommandLine;

public sealed class PowerShellCommandTextTests
{
    [Theory]
    [InlineData(@"C:\Models\idle.gr2", @"'C:\Models\idle.gr2'")]
    [InlineData(@"C:\Models\$(Get-Content secret).gr2", @"'C:\Models\$(Get-Content secret).gr2'")]
    [InlineData("C:\\Models\\tick`whoami.gr2", "'C:\\Models\\tick`whoami.gr2'")]
    [InlineData(@"C:\Models\Pat's idle.gr2", @"'C:\Models\Pat''s idle.gr2'")]
    public void QuoteLiteralSuppressesPowerShellExpansion(string value, string expected)
    {
        Assert.Equal(expected, PowerShellCommandText.QuoteLiteral(value));
    }
}
