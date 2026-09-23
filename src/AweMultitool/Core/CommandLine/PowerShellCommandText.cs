namespace AweMultitool.Core.CommandLine;

/// <summary>Formats literal values for commands intended to be pasted into PowerShell.</summary>
internal static class PowerShellCommandText
{
    /// <summary>
    ///     Quotes one argument without permitting variable, subexpression, or backtick expansion.
    ///     PowerShell represents an apostrophe inside a single-quoted string as two apostrophes.
    /// </summary>
    public static string QuoteLiteral(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
    }
}