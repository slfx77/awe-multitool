namespace AweMultitool.Core.Formats.Granny;

/// <summary>A pointer fix-up inside an expanded Granny 2 section.</summary>
public readonly record struct Gr2Relocation(int SourceOffset, Gr2Address Target);