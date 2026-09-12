namespace AweMultitool.Core.Formats.Granny;

/// <summary>The Granny generation and inexpensive model facts needed by source browsers.</summary>
public sealed record GrannyModelInfo(
    bool IsGranny2,
    bool HasModel,
    bool HasOwnAnimation);