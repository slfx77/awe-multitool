/*
 * Copyright (c) 2026 Stitchuuuu <stitchuuuu@icloud.com>
 * C# adaptation copyright (c) 2026 slfx77
 * Adapted from granny-ro-js at 955189e060bf38270cbc3ea8cba610e98c7f62dc.
 * https://github.com/Stitchuuuu/granny-ro-js
 * SPDX-License-Identifier: MIT
 */
using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Decodes the headerless Granny Bink texture stream without a native runtime.</summary>
internal static class Gr2BinkTextureDecoder
{
    private const long DefaultMaximumWorkingBytes = 256L * 1024 * 1024;
    private const int MaximumDimension = 65_536;
    // Bounded coefficient models and per-transform windows; independent of source header claims.
    private const int EntropyWorkspaceBytes = 2 * 1024 * 1024;

    /// <summary>Reports implemented subformats; bit 4 selects the newer entropy coder.</summary>
    public static bool IsSupported(int subFormat) => subFormat is >= 0 and <= 7;

    /// <summary>Checks dimensions, the working-memory budget and every plane extent before allocation.</summary>
    /// <param name="source">Borrowed bytes for one complete authored mip.</param>
    /// <param name="width">Visible image width, before 16-pixel wavelet padding.</param>
    /// <param name="height">Visible image height, before 16-pixel wavelet padding.</param>
    /// <param name="subFormat">Alpha bit 0, scaled-RGB bit 1 and newer entropy bit 2.</param>
    /// <param name="maximumWorkingBytes">Maximum decoded pixels, planes and entropy workspace in bytes.</param>
    /// <exception cref="InvalidDataException">Dimensions, budget or declared stream extents are invalid.</exception>
    /// <exception cref="NotSupportedException">The subformat is not implemented.</exception>
    public static void Validate(ReadOnlyMemory<byte> source, int width, int height, int subFormat,
        long maximumWorkingBytes = DefaultMaximumWorkingBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWorkingBytes);
        if (!IsSupported(subFormat))
            throw new NotSupportedException($"Granny Bink texture subformat {subFormat} is not implemented.");
        if (width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension)
            throw new InvalidDataException("Granny Bink texture dimensions are invalid.");
        long pixels = (long)width * height;
        if (pixels * 4 > Math.Min(maximumWorkingBytes, Array.MaxLength))
            throw new InvalidDataException("Granny Bink texture exceeds the decoded-pixel budget.");
        int planes = (subFormat & 1) == 0 ? 3 : 4;
        if (pixels <= 256)
        {
            if (source.Length != pixels * planes)
                throw new InvalidDataException("Granny Bink raw mip has an invalid stored byte count.");
            return;
        }
        long paddedPixels = (long)Align(width) * Align(height);
        long workspace = paddedPixels * sizeof(short) * (planes + 1) + Align(height) +
            pixels * 4 + EntropyWorkspaceBytes;
        if (paddedPixels > Array.MaxLength || workspace > maximumWorkingBytes)
            throw new InvalidDataException("Granny Bink texture exceeds the working-memory budget.");
        if (source.Length < sizeof(uint) ||
            BinaryPrimitives.ReadUInt32LittleEndian(source.Span) > maximumWorkingBytes)
            throw new InvalidDataException("Granny Bink texture has an invalid scratch-size header.");

        int cursor = sizeof(uint);
        for (int plane = 0; plane < planes; plane++)
        {
            if (source.Length - cursor < 8)
                throw new InvalidDataException("Granny Bink texture plane header is truncated.");
            uint arithmetic = BinaryPrimitives.ReadUInt32LittleEndian(source.Span[cursor..]);
            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(source.Span[(cursor + 4)..]);
            long length = 8L + arithmetic + raw;
            if (arithmetic < 4 || raw < 4 || (arithmetic & 3) != 0 || (raw & 3) != 0 ||
                length > source.Length - cursor)
                throw new InvalidDataException("Granny Bink texture plane lengths are invalid.");
            cursor += (int)length;
        }
        if (cursor != source.Length)
            throw new InvalidDataException("Granny Bink texture has trailing bytes after its planes.");
    }

    /// <summary>Returns owned straight RGBA pixels; no input storage or decoder state escapes this call.</summary>
    /// <param name="source">Borrowed bytes for a single mip, including its scratch-size header when compressed.</param>
    /// <param name="width">Visible image width.</param>
    /// <param name="height">Visible image height.</param>
    /// <param name="subFormat">The reflected alpha, color-space and entropy-revision flags.</param>
    /// <param name="maximumWorkingBytes">Bound for output and temporary allocations, checked before decoding.</param>
    /// <param name="cancellationToken">Cancels admission, entropy decoding, reconstruction and color conversion.</param>
    /// <returns>An independently owned row-major RGBA byte array.</returns>
    /// <exception cref="InvalidDataException">Input structure or entropy data is malformed or exceeds the budget.</exception>
    /// <exception cref="NotSupportedException">The subformat is not implemented.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled decoding.</exception>
    public static byte[] Decode(ReadOnlyMemory<byte> source, int width, int height, int subFormat,
        long maximumWorkingBytes = DefaultMaximumWorkingBytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Validate(source, width, height, subFormat, maximumWorkingBytes);
        int pixels = checked(width * height);
        var rgba = new byte[pixels * 4];
        bool alpha = (subFormat & 1) != 0;
        if (pixels <= 256)
        {
            var stored = source.Span;
            int components = alpha ? 4 : 3;
            for (int pixel = 0; pixel < pixels; pixel++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                stored.Slice(pixel * components, 3).CopyTo(rgba.AsSpan(pixel * 4, 3));
                rgba[pixel * 4 + 3] = alpha ? stored[pixel * components + 3] : byte.MaxValue;
            }
            return rgba;
        }

        int paddedWidth = Align(width), paddedHeight = Align(height);
        int planePixels = checked(paddedWidth * paddedHeight);
        var planes = new short[alpha ? 4 : 3][];
        var temp = new short[planePixels];
        var rowMask = new byte[paddedHeight];
        int cursor = sizeof(uint);
        for (int plane = 0; plane < planes.Length; plane++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var samples = planes[plane] = new short[planePixels];
            cursor += Gr2BinkPlane.Decode(source[cursor..], samples, paddedWidth, paddedHeight,
                plane == 0 ? rowMask : null, cancellationToken, newer: (subFormat & 4) != 0);
            for (int shift = 3; shift >= 0; shift--)
            {
                Gr2BinkWavelet.Transform(samples, paddedWidth << shift, paddedWidth >> shift,
                    paddedHeight >> shift, plane == 0 && shift == 0 ? rowMask : null, temp, cancellationToken);
            }
        }
        bool scaledRgb = (subFormat & 2) != 0;
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int input = y * paddedWidth + x, output = (y * width + x) * 4;
                int r, g, b;
                if (scaledRgb)
                {
                    r = planes[0][input] >> 2;
                    g = planes[1][input] >> 2;
                    b = planes[2][input] >> 2;
                }
                else
                {
                    r = planes[1][input];
                    b = planes[2][input];
                    g = planes[0][input] - (r + b) / 4;
                    r += g;
                    b += g;
                }
                rgba[output] = Clamp(r);
                rgba[output + 1] = Clamp(g);
                rgba[output + 2] = Clamp(b);
                int opacity = byte.MaxValue;
                if (alpha) opacity = scaledRgb ? planes[3][input] >> 2 : planes[3][input];
                rgba[output + 3] = Clamp(opacity);
            }
        }
        return rgba;
    }

    /// <summary>Rounds an admitted dimension to the stored wavelet grid.</summary>
    private static int Align(int value) => (value + 15) & ~15;

    /// <summary>Clamps a reconstructed signed color component to an eight-bit output channel.</summary>
    private static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);
}
