namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>One corner of a polygon: which vertex and normal it uses, and its texture coordinate.</summary>
public readonly record struct OmPolygonVertex(int VertexIndex, int NormalIndex, float U, float V);