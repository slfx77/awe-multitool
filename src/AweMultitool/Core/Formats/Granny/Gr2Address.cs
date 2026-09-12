namespace AweMultitool.Core.Formats.Granny;

/// <summary>An address within one expanded Granny 2 section.</summary>
public readonly record struct Gr2Address(int Section, int Offset);