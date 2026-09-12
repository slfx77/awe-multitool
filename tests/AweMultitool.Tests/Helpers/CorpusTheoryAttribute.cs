using System.Runtime.CompilerServices;

namespace AweMultitool.Tests.Helpers;

/// <summary>
///     The <see cref="TheoryAttribute" /> counterpart of <see cref="CorpusFactAttribute" />: a corpus
///     sweep run once per game, so a regression that loses one game's data cannot hide inside a correct
///     total. Marked explicit so the default run stays fast; include them with <c>--explicit on</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CorpusTheoryAttribute : TheoryAttribute
{
    public CorpusTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Explicit = true;
    }
}