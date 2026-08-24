using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AweMultitool;

/// <summary>
/// Turns decoded RGBA into something a XAML <c>Image</c> can show.
/// </summary>
/// <remarks>
/// <para>
/// Split in two on purpose. <see cref="ToPremultipliedBgra"/> is pure arithmetic and belongs on a
/// background thread; <see cref="CreateFromBgra"/> must run on the UI thread because
/// <see cref="WriteableBitmap"/> is a <c>DependencyObject</c>. Keeping them apart holds UI-thread work
/// for one gallery tile down to an allocation and a single buffer copy.
/// </para>
/// <para>
/// The conversion also zeroes colour wherever alpha is zero. <see cref="Core.Formats.Canvas.OmCvDecoder"/>
/// keeps the key colour in RGB and only clears alpha, so 435 canvases in this game carry a fully
/// transparent magenta or black under their visible pixels. A composition surface treats its pixels as
/// premultiplied, and those would show through as a ghost of the key colour. Zeroing is a no-op under
/// straight alpha and correct under premultiplied, so it is done unconditionally rather than after
/// establishing which one the framework wants.
/// </para>
/// </remarks>
internal static class BitmapHelper
{
    /// <summary>Converts straight RGBA to the premultiplied BGRA a XAML surface expects.</summary>
    internal static byte[] ToPremultipliedBgra(ReadOnlySpan<byte> rgba)
    {
        var bgra = new byte[rgba.Length];

        for (var i = 0; i < rgba.Length; i += 4)
        {
            var alpha = rgba[i + 3];
            if (alpha == 0)
            {
                continue; // already zeroed, and premultiplying by zero is what we want anyway
            }

            if (alpha == 0xFF)
            {
                bgra[i] = rgba[i + 2];
                bgra[i + 1] = rgba[i + 1];
                bgra[i + 2] = rgba[i];
                bgra[i + 3] = 0xFF;
                continue;
            }

            bgra[i] = (byte)(rgba[i + 2] * alpha / 255);
            bgra[i + 1] = (byte)(rgba[i + 1] * alpha / 255);
            bgra[i + 2] = (byte)(rgba[i] * alpha / 255);
            bgra[i + 3] = alpha;
        }

        return bgra;
    }

    /// <summary>Wraps premultiplied BGRA in a bitmap. UI thread only.</summary>
    internal static WriteableBitmap CreateFromBgra(int width, int height, byte[] bgra)
    {
        var bitmap = new WriteableBitmap(width, height);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(bgra, 0, bgra.Length);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    /// <summary>One-shot convenience for a single preview. UI thread only.</summary>
    internal static WriteableBitmap CreateFromRgba(int width, int height, ReadOnlySpan<byte> rgba) =>
        CreateFromBgra(width, height, ToPremultipliedBgra(rgba));
}
