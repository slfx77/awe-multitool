using System.Runtime.CompilerServices;

namespace AweMultitool.Tests.Helpers;

/// <summary>
///     A test that sweeps the whole game corpus. Marked explicit so the default run stays fast; include
///     them with <c>--explicit on</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CorpusFactAttribute : FactAttribute
{
    public CorpusFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Explicit = true;
    }
}