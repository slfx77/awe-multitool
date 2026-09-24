namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Identifies the exact retained source clip used for one static thumbnail, independently of verified idle provenance.</summary>
/// <param name="ClipIndex">Original normalized clip index, never a filename-derived choice.</param>
/// <param name="Name">Original source clip name for the tooltip.</param>
/// <param name="ClipCount">All retained clips, making first-of-many selection explicit.</param>
internal sealed record ModelThumbnailAnimation(int ClipIndex, string Name, int ClipCount);
