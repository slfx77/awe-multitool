namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>How a billboarded node tracks the camera.</summary>
public enum ModelBillboard
{
    /// <summary>Yaw only, staying upright. What a sprite tree does.</summary>
    Axial,

    /// <summary>Full facing, including pitch.</summary>
    Spherical
}