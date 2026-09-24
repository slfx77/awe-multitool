// SPDX-License-Identifier: 0BSD
using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Retains revision-two shape declarations previously ignored by preview conversion.</summary>
public sealed class OmShapeSourceMetadata
{
    /// <summary>Copies the ordered sphere list and retains original scalar and flag values.</summary>
    public OmShapeSourceMetadata(Vector4 globalBoundingSphere, float customFarZClip, ushort customFarZClipFlag,
        IEnumerable<Vector4> boundingSpheres, OmShapeNormalSummary normals)
    {
        GlobalBoundingSphere = globalBoundingSphere;
        CustomFarZClip = customFarZClip;
        CustomFarZClipFlag = customFarZClipFlag;
        BoundingSpheres = Array.AsReadOnly(boundingSpheres.ToArray());
        NormalSummary = normals;
    }

    /// <summary>The original global center and radius, independent of the visual sphere.</summary>
    public Vector4 GlobalBoundingSphere { get; }
    /// <summary>The original custom far-clip scalar; no world-unit conversion has been applied.</summary>
    public float CustomFarZClip { get; }
    /// <summary>The original 16-bit enable flag, including noncanonical nonzero values.</summary>
    public ushort CustomFarZClipFlag { get; }
    /// <summary>Every original bounding sphere in encoded order.</summary>
    public IReadOnlyList<Vector4> BoundingSpheres { get; }
    /// <summary>Complete counts of zero/nonfinite directions; original arrays and polygon values retain their bits.</summary>
    public OmShapeNormalSummary NormalSummary { get; }
}
