namespace AweMultitool.Tests.Helpers;

internal readonly record struct ScaleAwareEdgeChangeMetrics(
    float WorstFrameP99OverBindP99,
    float MaximumOverLongestBind,
    int Edges);