/*
 * Bink video plane decoder
 * Copyright (c) 2009 Konstantin Shishkov
 * C# adaptation copyright (c) 2026 slfx77
 * Modified for JimmyPCTool on 2026-08-31.
 *
 * Adapted from FFmpeg's libavcodec/bink.c at revision
 * 818cecc6e1afab932cf4d40ef0d7b8cd40311a17:
 * https://github.com/FFmpeg/FFmpeg/blob/818cecc6e1afab932cf4d40ef0d7b8cd40311a17/libavcodec/bink.c
 *
 * This file is free software; you can redistribute it and/or modify it under
 * the terms of the GNU Lesser General Public License as published by the Free
 * Software Foundation; either version 2.1 of the License, or (at your option)
 * any later version.
 *
 * This file is distributed in the hope that it will be useful, but WITHOUT
 * ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or
 * FITNESS FOR A PARTICULAR PURPOSE. See the GNU Lesser General Public License
 * for more details.
 *
 * SPDX-License-Identifier: LGPL-2.1-or-later
 */

namespace AweMultitool.Core.Formats.Bink;

/// <summary>Decodes one BIKi video plane from its little-endian bitstream.</summary>
internal static class BinkPlaneDecoder
{
    private const int BlockSide = 8;
    private const int BlockArea = BlockSide * BlockSide;

    public static byte[] Decode(BinkBitReader reader, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var blockWidth = checked((width + (BlockSide - 1)) / BlockSide);
        var blockHeight = checked((height + (BlockSide - 1)) / BlockSide);
        var stride = checked(blockWidth * BlockSide);
        var paddedHeight = checked(blockHeight * BlockSide);
        var bundles = BinkBundles.Initialize(reader, width, blockWidth);
        var paddedPlane = new byte[checked(stride * paddedHeight)];

        for (var blockY = 0; blockY < blockHeight; blockY++)
        {
            bundles.ReadRow(reader);
            var blockX = 0;
            while (blockX < blockWidth)
            {
                var type = ReadBlockType(bundles.BlockType(), "block");

                // The encoded block grid repeats a 16x16 marker on its covered row/column.
                // Those companion markers consume two horizontal block positions and no payload.
                if (type == BlockType.Scaled &&
                    ((blockY & 1) != 0 || (blockX & 1) != 0))
                {
                    blockX += 2;
                    continue;
                }

                var x = blockX * BlockSide;
                var y = blockY * BlockSide;
                switch (type)
                {
                    case BlockType.Skip:
                        // A one-frame texture has no previous frame. Bink aliases its current
                        // frame as the reference in that case, so a skip is a no-op.
                        break;

                    case BlockType.Scaled:
                        DecodeScaledBlock(
                            reader,
                            bundles,
                            paddedPlane,
                            stride,
                            paddedHeight,
                            x,
                            y);
                        blockX += 2;
                        break;

                    case BlockType.Motion:
                        CopyMotionBlock(
                            bundles,
                            paddedPlane,
                            stride,
                            paddedHeight,
                            x,
                            y);
                        break;

                    case BlockType.Run:
                        {
                            Span<byte> pixels = stackalloc byte[BlockArea];
                            DecodeRunBlock(reader, bundles, pixels);
                            BinkDsp.Raw8x8(
                                paddedPlane, stride, paddedHeight, stride, x, y, pixels);
                            break;
                        }

                    case BlockType.Residue:
                        {
                            CopyMotionBlock(
                                bundles,
                                paddedPlane,
                                stride,
                                paddedHeight,
                                x,
                                y);
                            Span<int> residue = stackalloc int[BlockArea];
                            BinkDsp.ReadResidue(reader, residue, (int)reader.GetBits(7));
                            BinkDsp.AddResidue8x8(
                                paddedPlane, stride, paddedHeight, stride, x, y, residue);
                            break;
                        }

                    case BlockType.Intra:
                        {
                            Span<int> coefficients = stackalloc int[BlockArea];
                            coefficients.Clear();
                            coefficients[0] = bundles.IntraDc();
                            BinkDsp.ReadDctCoefficients(
                                reader,
                                coefficients,
                                -1,
                                BinkQuantizationKind.Intra);
                            BinkDsp.IdctPut(
                                paddedPlane, stride, paddedHeight, stride, x, y, coefficients);
                            break;
                        }

                    case BlockType.Fill:
                        BinkDsp.Fill8x8(
                            paddedPlane,
                            stride,
                            paddedHeight,
                            stride,
                            x,
                            y,
                            bundles.Color());
                        break;

                    case BlockType.Inter:
                        {
                            CopyMotionBlock(
                                bundles,
                                paddedPlane,
                                stride,
                                paddedHeight,
                                x,
                                y);
                            Span<int> coefficients = stackalloc int[BlockArea];
                            coefficients.Clear();
                            coefficients[0] = bundles.InterDc();
                            BinkDsp.ReadDctCoefficients(
                                reader,
                                coefficients,
                                -1,
                                BinkQuantizationKind.Inter);
                            BinkDsp.IdctAdd(
                                paddedPlane, stride, paddedHeight, stride, x, y, coefficients);
                            break;
                        }

                    case BlockType.Pattern:
                        DecodePatternBlock(
                            bundles,
                            paddedPlane,
                            stride,
                            paddedHeight,
                            x,
                            y);
                        break;

                    case BlockType.Raw:
                        {
                            Span<byte> pixels = stackalloc byte[BlockArea];
                            for (var index = 0; index < pixels.Length; index++)
                            {
                                pixels[index] = bundles.Color();
                            }

                            BinkDsp.Raw8x8(
                                paddedPlane, stride, paddedHeight, stride, x, y, pixels);
                            break;
                        }

                    default:
                        throw new InvalidDataException(
                            $"Unsupported Bink block type {(byte)type} at ({blockX},{blockY}).");
                }

                if (type != BlockType.Scaled)
                {
                    blockX++;
                }
            }
        }

        reader.AlignTo32();
        return CropPlane(paddedPlane, width, height, stride);
    }

    private static void DecodeScaledBlock(
        BinkBitReader reader,
        BinkBundles bundles,
        Span<byte> plane,
        int stride,
        int height,
        int x,
        int y)
    {
        var subtype = ReadBlockType(bundles.SubBlockType(), "scaled sub-block");
        Span<byte> pixels = stackalloc byte[BlockArea];
        switch (subtype)
        {
            case BlockType.Run:
                DecodeRunBlock(reader, bundles, pixels);
                break;

            case BlockType.Intra:
                {
                    Span<int> coefficients = stackalloc int[BlockArea];
                    coefficients.Clear();
                    coefficients[0] = bundles.IntraDc();
                    BinkDsp.ReadDctCoefficients(
                        reader,
                        coefficients,
                        -1,
                        BinkQuantizationKind.Intra);
                    BinkDsp.IdctPut(pixels, BlockSide, BlockSide, BlockSide, 0, 0, coefficients);
                    break;
                }

            case BlockType.Fill:
                pixels.Fill(bundles.Color());
                break;

            case BlockType.Pattern:
                {
                    var color0 = bundles.Color();
                    var color1 = bundles.Color();
                    Span<byte> rowPatterns = stackalloc byte[BlockSide];
                    for (var row = 0; row < rowPatterns.Length; row++)
                    {
                        rowPatterns[row] = bundles.Pattern();
                    }

                    BinkDsp.Pattern8x8(
                        pixels,
                        BlockSide,
                        BlockSide,
                        BlockSide,
                        0,
                        0,
                        color0,
                        color1,
                        rowPatterns);
                    break;
                }

            case BlockType.Raw:
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = bundles.Color();
                }

                break;

            default:
                throw new InvalidDataException(
                    $"Unsupported Bink scaled sub-block type {(byte)subtype}.");
        }

        BinkDsp.Scale2x8x8(pixels, plane, stride, height, stride, x, y);
    }

    private static void DecodeRunBlock(
        BinkBitReader reader, BinkBundles bundles, Span<byte> pixels)
    {
        if (pixels.Length < BlockArea)
        {
            throw new ArgumentException("A Bink run block needs 64 pixels.", nameof(pixels));
        }

        var scan = BinkDsp.GetPatternScan((int)reader.GetBits(4));
        var decoded = 0;
        do
        {
            var run = bundles.Run() + 1;
            if (run > BlockArea - decoded)
            {
                throw new InvalidDataException(
                    $"Bink run of {run} pixels exceeds the remaining {BlockArea - decoded}.");
            }

            if (reader.GetBit() != 0)
            {
                var color = bundles.Color();
                for (var index = 0; index < run; index++)
                {
                    pixels[scan[decoded++]] = color;
                }
            }
            else
            {
                for (var index = 0; index < run; index++)
                {
                    pixels[scan[decoded++]] = bundles.Color();
                }
            }
        } while (decoded < BlockArea - 1);

        if (decoded == BlockArea - 1)
        {
            pixels[scan[decoded]] = bundles.Color();
        }
    }

    private static void DecodePatternBlock(
        BinkBundles bundles,
        Span<byte> plane,
        int stride,
        int height,
        int x,
        int y)
    {
        var color0 = bundles.Color();
        var color1 = bundles.Color();
        Span<byte> rowPatterns = stackalloc byte[BlockSide];
        for (var row = 0; row < rowPatterns.Length; row++)
        {
            rowPatterns[row] = bundles.Pattern();
        }

        BinkDsp.Pattern8x8(
            plane,
            stride,
            height,
            stride,
            x,
            y,
            color0,
            color1,
            rowPatterns);
    }

    private static void CopyMotionBlock(
        BinkBundles bundles,
        Span<byte> plane,
        int stride,
        int height,
        int x,
        int y)
    {
        var sourceX = x + bundles.MotionX();
        var sourceY = y + bundles.MotionY();
        BinkDsp.Copy8x8(
            plane,
            stride,
            height,
            stride,
            sourceX,
            sourceY,
            plane,
            stride,
            height,
            stride,
            x,
            y);
    }

    private static BlockType ReadBlockType(byte value, string label)
    {
        if (value > (byte)BlockType.Raw)
        {
            throw new InvalidDataException($"Bink {label} type {value} is out of range.");
        }

        return (BlockType)value;
    }

    private static byte[] CropPlane(ReadOnlySpan<byte> padded, int width, int height, int stride)
    {
        var result = new byte[checked(width * height)];
        for (var row = 0; row < height; row++)
        {
            padded.Slice(row * stride, width).CopyTo(result.AsSpan(row * width, width));
        }

        return result;
    }

    private enum BlockType : byte
    {
        Skip = 0,
        Scaled = 1,
        Motion = 2,
        Run = 3,
        Residue = 4,
        Intra = 5,
        Fill = 6,
        Inter = 7,
        Pattern = 8,
        Raw = 9
    }
}