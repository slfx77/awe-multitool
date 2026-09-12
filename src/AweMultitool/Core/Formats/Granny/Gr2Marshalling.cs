namespace AweMultitool.Core.Formats.Granny;

/// <summary>A typed array that Granny must marshal after expanding a section.</summary>
public readonly record struct Gr2Marshalling(
    int Count,
    int Offset,
    Gr2Address Type);