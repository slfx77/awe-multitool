using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Supplies canvas metadata to the shared virtualized thumbnail presentation.</summary>
public sealed class CanvasGalleryItem : ThumbnailItem<CanvasRef>
{
    /// <summary>Reports decoded dimensions and container bit depth when the source supplies a valid header.</summary>
    public override string Caption
    {
        get
        {
            if (Reference.Info is not { } info)
            {
                return "unreadable header";
            }

            return Reference.Origin == CanvasOrigin.LooseFile
                ? $"{info.Width}×{info.Height}"
                : $"{info.Width}×{info.Height} · {info.Depth}-bit";
        }
    }

    /// <summary>Distinguishes recovered container data from loose source files.</summary>
    public override string Badge => Reference.Origin switch
    {
        CanvasOrigin.Recovered => "recovered",
        CanvasOrigin.LooseFile => "loose",
        _ => ""
    };

}
