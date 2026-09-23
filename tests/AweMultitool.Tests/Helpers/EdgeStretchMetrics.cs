namespace AweMultitool.Tests.Helpers;

internal readonly record struct EdgeStretchMetrics(
    float Maximum,
    float WorstFrameP99,
    int Edges,
    int WorstFrameOverThree);