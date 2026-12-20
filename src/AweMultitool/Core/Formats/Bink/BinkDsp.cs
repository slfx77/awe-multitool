/*
 * Bink video decoder DSP and coefficient routines
 * Copyright (c) 2009 Konstantin Shishkov
 * C# adaptation copyright (c) 2026 slfx77
 * Modified for JimmyPCTool on 2026-08-31.
 * Separated the read-only DSP tables for AWE Multitool on 2026-12-20.
 *
 * Adapted from FFmpeg's libavcodec/bink.c, libavcodec/binkdata.h, and
 * libavcodec/binkdsp.c at revision 818cecc6e1afab932cf4d40ef0d7b8cd40311a17:
 * https://github.com/FFmpeg/FFmpeg/tree/818cecc6e1afab932cf4d40ef0d7b8cd40311a17/libavcodec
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

/// <summary>
///     Reconstructs Bink 8-by-8 pixel blocks. Entropy bundles and container parsing deliberately live
///     outside this class; this class owns only coefficient, inverse-transform, and pixel-plane math.
/// </summary>
internal static class BinkDsp
{
    private const int BlockSide = 8;
    private const int BlockArea = BlockSide * BlockSide;
    private const int ListCapacity = BlockArea * 2;
    private const int MaximumResidueMasks = 127;
    private const int IdctA1 = 2896;
    private const int IdctA2 = 2217;
    private const int IdctA3 = 3784;
    private const int IdctA4 = -5352;

    /// <summary>Returns one of the sixteen 64-entry scan patterns used by run-fill blocks.</summary>
    public static ReadOnlySpan<byte> GetPatternScan(int index)
    {
        if ((uint)index >= BinkDspTables.PatternCount)
        {
            throw new InvalidDataException($"Bink scan-pattern index {index} is out of range.");
        }

        return BinkDspTables.PatternScans.Slice(index * BlockArea, BlockArea);
    }

    /// <summary>
    ///     Reads and unquantizes the AC coefficients for a DCT block whose DC coefficient is already in
    ///     <paramref name="block" />[0]. Returns the effective quantizer index. An
    ///     <paramref name="initialQuantizer" /> of -1 reads that index from the bitstream.
    /// </summary>
    public static int ReadDctCoefficients(
        BinkBitReader reader,
        Span<int> block,
        int initialQuantizer,
        BinkQuantizationKind quantizationKind)
    {
        ArgumentNullException.ThrowIfNull(reader);
        RequireBlock(block, nameof(block));
        if (initialQuantizer is < -1 or > 15)
        {
            throw new InvalidDataException(
                $"Bink DCT quantizer {initialQuantizer} is outside -1..15.");
        }

        if (quantizationKind is not (BinkQuantizationKind.Intra or BinkQuantizationKind.Inter))
        {
            throw new ArgumentOutOfRangeException(nameof(quantizationKind));
        }

        var dc = block[0];
        block[..BlockArea].Clear();
        block[0] = dc;

        Span<int> coefficientList = stackalloc int[ListCapacity];
        Span<byte> modeList = stackalloc byte[ListCapacity];
        Span<byte> decodedScanIndices = stackalloc byte[BlockArea];
        var listStart = BlockArea;
        var listEnd = BlockArea;
        var decodedCount = 0;

        AppendListEntry(coefficientList, modeList, ref listEnd, 4, 0);
        AppendListEntry(coefficientList, modeList, ref listEnd, 24, 0);
        AppendListEntry(coefficientList, modeList, ref listEnd, 44, 0);
        AppendListEntry(coefficientList, modeList, ref listEnd, 1, 3);
        AppendListEntry(coefficientList, modeList, ref listEnd, 2, 3);
        AppendListEntry(coefficientList, modeList, ref listEnd, 3, 3);

        for (var magnitudeBits = (int)reader.GetBits(4) - 1;
             magnitudeBits >= 0;
             magnitudeBits--)
        {
            var listPosition = listStart;
            while (listPosition < listEnd)
            {
                var coefficient = coefficientList[listPosition];
                var mode = modeList[listPosition];
                if ((mode | coefficient) == 0 || reader.GetBit() == 0)
                {
                    listPosition++;
                    continue;
                }

                switch (mode)
                {
                    case 0:
                        coefficientList[listPosition] = coefficient + 4;
                        modeList[listPosition] = 1;
                        ReadCoefficientGroup(
                            reader,
                            block,
                            coefficientList,
                            modeList,
                            decodedScanIndices,
                            ref listStart,
                            ref decodedCount,
                            coefficient,
                            magnitudeBits);
                        break;

                    case 1:
                        modeList[listPosition] = 2;
                        for (var index = 0; index < 3; index++)
                        {
                            coefficient += 4;
                            AppendListEntry(
                                coefficientList,
                                modeList,
                                ref listEnd,
                                coefficient,
                                2);
                        }

                        break;

                    case 2:
                        coefficientList[listPosition] = 0;
                        modeList[listPosition] = 0;
                        listPosition++;
                        ReadCoefficientGroup(
                            reader,
                            block,
                            coefficientList,
                            modeList,
                            decodedScanIndices,
                            ref listStart,
                            ref decodedCount,
                            coefficient,
                            magnitudeBits);
                        break;

                    case 3:
                        SetDctCoefficient(
                            reader,
                            block,
                            decodedScanIndices,
                            ref decodedCount,
                            coefficient,
                            magnitudeBits);
                        coefficientList[listPosition] = 0;
                        modeList[listPosition] = 0;
                        listPosition++;
                        break;

                    default:
                        throw new InvalidDataException($"Bink DCT list mode {mode} is invalid.");
                }
            }
        }

        var quantizer = initialQuantizer == -1
            ? (int)reader.GetBits(4)
            : initialQuantizer;
        Unquantize(
            block,
            decodedScanIndices[..decodedCount],
            quantizer,
            quantizationKind);
        return quantizer;
    }

    /// <summary>Reads an additive 8-by-8 residue block.</summary>
    public static void ReadResidue(BinkBitReader reader, Span<int> block, int masksCount)
    {
        ArgumentNullException.ThrowIfNull(reader);
        RequireBlock(block, nameof(block));
        if ((uint)masksCount > MaximumResidueMasks)
        {
            throw new InvalidDataException(
                $"Bink residue mask count {masksCount} is outside 0..{MaximumResidueMasks}.");
        }

        block[..BlockArea].Clear();
        Span<int> coefficientList = stackalloc int[ListCapacity];
        Span<byte> modeList = stackalloc byte[ListCapacity];
        Span<byte> nonzeroCoefficients = stackalloc byte[BlockArea];
        var listStart = BlockArea;
        var listEnd = BlockArea;
        var nonzeroCount = 0;

        AppendListEntry(coefficientList, modeList, ref listEnd, 4, 0);
        AppendListEntry(coefficientList, modeList, ref listEnd, 24, 0);
        AppendListEntry(coefficientList, modeList, ref listEnd, 44, 0);
        AppendListEntry(coefficientList, modeList, ref listEnd, 0, 2);

        for (var mask = 1 << (int)reader.GetBits(3); mask != 0; mask >>= 1)
        {
            for (var index = 0; index < nonzeroCount; index++)
            {
                if (reader.GetBit() == 0)
                {
                    continue;
                }

                var coefficientIndex = nonzeroCoefficients[index];
                block[coefficientIndex] = block[coefficientIndex] < 0
                    ? block[coefficientIndex] - mask
                    : block[coefficientIndex] + mask;
                if (--masksCount < 0)
                {
                    return;
                }
            }

            var listPosition = listStart;
            while (listPosition < listEnd)
            {
                var coefficient = coefficientList[listPosition];
                var mode = modeList[listPosition];
                if ((mode | coefficient) == 0 || reader.GetBit() == 0)
                {
                    listPosition++;
                    continue;
                }

                switch (mode)
                {
                    case 0:
                        coefficientList[listPosition] = coefficient + 4;
                        modeList[listPosition] = 1;
                        if (ReadResidueGroup(
                                reader,
                                block,
                                coefficientList,
                                modeList,
                                nonzeroCoefficients,
                                ref listStart,
                                ref nonzeroCount,
                                ref masksCount,
                                coefficient,
                                mask))
                        {
                            return;
                        }

                        break;

                    case 1:
                        modeList[listPosition] = 2;
                        for (var index = 0; index < 3; index++)
                        {
                            coefficient += 4;
                            AppendListEntry(
                                coefficientList,
                                modeList,
                                ref listEnd,
                                coefficient,
                                2);
                        }

                        break;

                    case 2:
                        coefficientList[listPosition] = 0;
                        modeList[listPosition] = 0;
                        listPosition++;
                        if (ReadResidueGroup(
                                reader,
                                block,
                                coefficientList,
                                modeList,
                                nonzeroCoefficients,
                                ref listStart,
                                ref nonzeroCount,
                                ref masksCount,
                                coefficient,
                                mask))
                        {
                            return;
                        }

                        break;

                    case 3:
                        AddResidueCoefficient(
                            reader,
                            block,
                            nonzeroCoefficients,
                            ref nonzeroCount,
                            coefficient,
                            mask);
                        coefficientList[listPosition] = 0;
                        modeList[listPosition] = 0;
                        listPosition++;
                        if (--masksCount < 0)
                        {
                            return;
                        }

                        break;

                    default:
                        throw new InvalidDataException($"Bink residue list mode {mode} is invalid.");
                }
            }
        }
    }

    /// <summary>Writes a constant 8-by-8 block, clipping a partial block at the plane edges.</summary>
    public static void Fill8x8(
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y,
        byte value)
    {
        GetVisibleRegion(plane.Length, width, height, stride, x, y, BlockSide, out var columns, out var rows);
        for (var row = 0; row < rows; row++)
        {
            plane.Slice((y + row) * stride + x, columns).Fill(value);
        }
    }

    /// <summary>Writes a two-colour pattern block, clipping a partial block at the plane edges.</summary>
    public static void Pattern8x8(
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y,
        byte color0,
        byte color1,
        ReadOnlySpan<byte> rowPatterns)
    {
        if (rowPatterns.Length < BlockSide)
        {
            throw new ArgumentException("A Bink pattern block needs eight row masks.", nameof(rowPatterns));
        }

        GetVisibleRegion(plane.Length, width, height, stride, x, y, BlockSide, out var columns, out var rows);
        for (var row = 0; row < rows; row++)
        {
            var pattern = rowPatterns[row];
            var destination = (y + row) * stride + x;
            for (var column = 0; column < columns; column++)
            {
                plane[destination + column] = ((pattern >> column) & 1) == 0
                    ? color0
                    : color1;
            }
        }
    }

    /// <summary>Writes a row-major raw 8-by-8 block, clipping at the plane edges.</summary>
    public static void Raw8x8(
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y,
        ReadOnlySpan<byte> pixels)
    {
        RequireBlock(pixels, nameof(pixels));
        GetVisibleRegion(plane.Length, width, height, stride, x, y, BlockSide, out var columns, out var rows);
        for (var row = 0; row < rows; row++)
        {
            pixels.Slice(row * BlockSide, columns).CopyTo(
                plane.Slice((y + row) * stride + x, columns));
        }
    }

    /// <summary>Adds a decoded residue block with Bink's byte-wrapping arithmetic.</summary>
    public static void AddResidue8x8(
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y,
        ReadOnlySpan<int> residue)
    {
        RequireBlock(residue, nameof(residue));
        GetVisibleRegion(plane.Length, width, height, stride, x, y, BlockSide, out var columns, out var rows);
        for (var row = 0; row < rows; row++)
        {
            var destination = (y + row) * stride + x;
            var source = row * BlockSide;
            for (var column = 0; column < columns; column++)
            {
                plane[destination + column] = unchecked(
                    (byte)(plane[destination + column] + residue[source + column]));
            }
        }
    }

    /// <summary>Copies an 8-by-8 motion block and safely handles aliased source/destination planes.</summary>
    public static void Copy8x8(
        ReadOnlySpan<byte> sourcePlane,
        int sourceWidth,
        int sourceHeight,
        int sourceStride,
        int sourceX,
        int sourceY,
        Span<byte> destinationPlane,
        int destinationWidth,
        int destinationHeight,
        int destinationStride,
        int destinationX,
        int destinationY)
    {
        ValidatePlane(sourcePlane.Length, sourceWidth, sourceHeight, sourceStride, "source");
        GetVisibleRegion(
            destinationPlane.Length,
            destinationWidth,
            destinationHeight,
            destinationStride,
            destinationX,
            destinationY,
            BlockSide,
            out var columns,
            out var rows);
        if (sourceX < 0 || sourceY < 0 ||
            (long)sourceX + columns > sourceWidth ||
            (long)sourceY + rows > sourceHeight)
        {
            throw new InvalidDataException(
                $"Bink motion block ({sourceX},{sourceY}) {columns}x{rows} lies outside " +
                $"the {sourceWidth}x{sourceHeight} source plane.");
        }

        Span<byte> snapshot = stackalloc byte[BlockArea];
        for (var row = 0; row < rows; row++)
        {
            sourcePlane.Slice((sourceY + row) * sourceStride + sourceX, columns)
                .CopyTo(snapshot.Slice(row * BlockSide, columns));
        }

        for (var row = 0; row < rows; row++)
        {
            snapshot.Slice(row * BlockSide, columns).CopyTo(
                destinationPlane.Slice(
                    (destinationY + row) * destinationStride + destinationX,
                    columns));
        }
    }

    /// <summary>Scales one 8-by-8 block to 16-by-16 using nearest-neighbour replication.</summary>
    public static void Scale2x8x8(
        ReadOnlySpan<byte> source,
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y)
    {
        RequireBlock(source, nameof(source));
        GetVisibleRegion(
            plane.Length,
            width,
            height,
            stride,
            x,
            y,
            BlockSide * 2,
            out var columns,
            out var rows);
        for (var row = 0; row < rows; row++)
        {
            var destination = (y + row) * stride + x;
            var sourceRow = (row >> 1) * BlockSide;
            for (var column = 0; column < columns; column++)
            {
                plane[destination + column] = source[sourceRow + (column >> 1)];
            }
        }
    }

    /// <summary>Runs the Bink integer IDCT and replaces an 8-by-8 destination block.</summary>
    public static void IdctPut(
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y,
        ReadOnlySpan<int> coefficients)
    {
        RequireBlock(coefficients, nameof(coefficients));
        Span<int> pixels = stackalloc int[BlockArea];
        InverseDct(coefficients, pixels);
        GetVisibleRegion(plane.Length, width, height, stride, x, y, BlockSide, out var columns, out var rows);
        for (var row = 0; row < rows; row++)
        {
            var destination = (y + row) * stride + x;
            var source = row * BlockSide;
            for (var column = 0; column < columns; column++)
            {
                plane[destination + column] = unchecked((byte)pixels[source + column]);
            }
        }
    }

    /// <summary>Runs the Bink integer IDCT and adds it to an 8-by-8 destination block.</summary>
    public static void IdctAdd(
        Span<byte> plane,
        int width,
        int height,
        int stride,
        int x,
        int y,
        ReadOnlySpan<int> coefficients)
    {
        RequireBlock(coefficients, nameof(coefficients));
        Span<int> pixels = stackalloc int[BlockArea];
        InverseDct(coefficients, pixels);
        GetVisibleRegion(plane.Length, width, height, stride, x, y, BlockSide, out var columns, out var rows);
        for (var row = 0; row < rows; row++)
        {
            var destination = (y + row) * stride + x;
            var source = row * BlockSide;
            for (var column = 0; column < columns; column++)
            {
                plane[destination + column] = unchecked(
                    (byte)(plane[destination + column] + pixels[source + column]));
            }
        }
    }

    private static void ReadCoefficientGroup(
        BinkBitReader reader,
        Span<int> block,
        Span<int> coefficientList,
        Span<byte> modeList,
        Span<byte> decodedScanIndices,
        ref int listStart,
        ref int decodedCount,
        int coefficient,
        int magnitudeBits)
    {
        for (var index = 0; index < 4; index++, coefficient++)
        {
            RequireCoefficientIndex(coefficient);
            if (reader.GetBit() != 0)
            {
                PrependListEntry(
                    coefficientList,
                    modeList,
                    ref listStart,
                    coefficient,
                    3);
            }
            else
            {
                SetDctCoefficient(
                    reader,
                    block,
                    decodedScanIndices,
                    ref decodedCount,
                    coefficient,
                    magnitudeBits);
            }
        }
    }

    private static void SetDctCoefficient(
        BinkBitReader reader,
        Span<int> block,
        Span<byte> decodedScanIndices,
        ref int decodedCount,
        int scanIndex,
        int magnitudeBits)
    {
        RequireCoefficientIndex(scanIndex);
        if ((uint)decodedCount >= BlockArea)
        {
            throw new InvalidDataException("Bink DCT block contains too many coefficients.");
        }

        var magnitude = magnitudeBits == 0
            ? 1
            : (int)reader.GetBits(magnitudeBits) | (1 << magnitudeBits);
        if (reader.GetBit() != 0)
        {
            magnitude = -magnitude;
        }

        block[BinkDspTables.CoefficientScan[scanIndex]] = magnitude;
        decodedScanIndices[decodedCount++] = (byte)scanIndex;
    }

    private static bool ReadResidueGroup(
        BinkBitReader reader,
        Span<int> block,
        Span<int> coefficientList,
        Span<byte> modeList,
        Span<byte> nonzeroCoefficients,
        ref int listStart,
        ref int nonzeroCount,
        ref int masksCount,
        int coefficient,
        int mask)
    {
        for (var index = 0; index < 4; index++, coefficient++)
        {
            RequireCoefficientIndex(coefficient);
            if (reader.GetBit() != 0)
            {
                PrependListEntry(
                    coefficientList,
                    modeList,
                    ref listStart,
                    coefficient,
                    3);
            }
            else
            {
                AddResidueCoefficient(
                    reader,
                    block,
                    nonzeroCoefficients,
                    ref nonzeroCount,
                    coefficient,
                    mask);
                if (--masksCount < 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AddResidueCoefficient(
        BinkBitReader reader,
        Span<int> block,
        Span<byte> nonzeroCoefficients,
        ref int nonzeroCount,
        int scanIndex,
        int mask)
    {
        RequireCoefficientIndex(scanIndex);
        if ((uint)nonzeroCount >= BlockArea)
        {
            throw new InvalidDataException("Bink residue contains too many nonzero coefficients.");
        }

        var coefficientIndex = BinkDspTables.CoefficientScan[scanIndex];
        nonzeroCoefficients[nonzeroCount++] = coefficientIndex;
        block[coefficientIndex] = reader.GetBit() == 0 ? mask : -mask;
    }

    private static void AppendListEntry(
        Span<int> coefficientList,
        Span<byte> modeList,
        ref int listEnd,
        int coefficient,
        byte mode)
    {
        if ((uint)listEnd >= ListCapacity)
        {
            throw new InvalidDataException("Bink coefficient list exceeds its 128-entry limit.");
        }

        coefficientList[listEnd] = coefficient;
        modeList[listEnd] = mode;
        listEnd++;
    }

    private static void PrependListEntry(
        Span<int> coefficientList,
        Span<byte> modeList,
        ref int listStart,
        int coefficient,
        byte mode)
    {
        if (listStart == 0)
        {
            throw new InvalidDataException("Bink coefficient list exceeds its 128-entry limit.");
        }

        listStart--;
        coefficientList[listStart] = coefficient;
        modeList[listStart] = mode;
    }

    private static void Unquantize(
        Span<int> block,
        ReadOnlySpan<byte> decodedScanIndices,
        int quantizer,
        BinkQuantizationKind quantizationKind)
    {
        if ((uint)quantizer >= BinkDspTables.QuantizerCount)
        {
            throw new InvalidDataException($"Bink DCT quantizer {quantizer} is outside 0..15.");
        }

        var matrix = quantizationKind == BinkQuantizationKind.Intra
            ? BinkDspTables.IntraQuantizers.Slice(quantizer * BlockArea, BlockArea)
            : BinkDspTables.InterQuantizers.Slice(quantizer * BlockArea, BlockArea);
        block[0] = MultiplyQuantized(block[0], matrix[0]);
        foreach (var scanIndex in decodedScanIndices)
        {
            var coefficientIndex = BinkDspTables.CoefficientScan[scanIndex];
            block[coefficientIndex] = MultiplyQuantized(
                block[coefficientIndex],
                matrix[scanIndex]);
        }
    }

    private static int MultiplyQuantized(int value, uint quantizer)
    {
        return unchecked((int)((uint)value * quantizer)) >> 11;
    }

    private static void InverseDct(ReadOnlySpan<int> coefficients, Span<int> pixels)
    {
        Span<int> temporary = stackalloc int[BlockArea];
        for (var column = 0; column < BlockSide; column++)
        {
            if ((coefficients[column + 8] |
                 coefficients[column + 16] |
                 coefficients[column + 24] |
                 coefficients[column + 32] |
                 coefficients[column + 40] |
                 coefficients[column + 48] |
                 coefficients[column + 56]) == 0)
            {
                for (var row = 0; row < BlockSide; row++)
                {
                    temporary[row * BlockSide + column] = coefficients[column];
                }
            }
            else
            {
                IdctTransform(coefficients, column, BlockSide, temporary, column, BlockSide, false);
            }
        }

        for (var row = 0; row < BlockSide; row++)
        {
            var offset = row * BlockSide;
            IdctTransform(temporary, offset, 1, pixels, offset, 1, true);
        }
    }

    private static void IdctTransform(
        ReadOnlySpan<int> source,
        int sourceOffset,
        int sourceStep,
        Span<int> destination,
        int destinationOffset,
        int destinationStep,
        bool round)
    {
        unchecked
        {
            var s0 = source[sourceOffset];
            var s1 = source[sourceOffset + sourceStep];
            var s2 = source[sourceOffset + 2 * sourceStep];
            var s3 = source[sourceOffset + 3 * sourceStep];
            var s4 = source[sourceOffset + 4 * sourceStep];
            var s5 = source[sourceOffset + 5 * sourceStep];
            var s6 = source[sourceOffset + 6 * sourceStep];
            var s7 = source[sourceOffset + 7 * sourceStep];

            var a0 = s0 + s4;
            var a1 = s0 - s4;
            var a2 = s2 + s6;
            var a3 = MultiplyIdct(IdctA1, s2 - s6);
            var a4 = s5 + s3;
            var a5 = s5 - s3;
            var a6 = s1 + s7;
            var a7 = s1 - s7;
            var b0 = a4 + a6;
            var b1 = MultiplyIdct(IdctA3, a5 + a7);
            var b2 = MultiplyIdct(IdctA4, a5) - b0 + b1;
            var b3 = MultiplyIdct(IdctA1, a6 - a4) - b2;
            var b4 = MultiplyIdct(IdctA2, a7) + b3 - b1;

            StoreTransform(destination, destinationOffset, destinationStep, 0, a0 + a2 + b0, round);
            StoreTransform(destination, destinationOffset, destinationStep, 1, a1 + a3 - a2 + b2, round);
            StoreTransform(destination, destinationOffset, destinationStep, 2, a1 - a3 + a2 + b3, round);
            StoreTransform(destination, destinationOffset, destinationStep, 3, a0 - a2 - b4, round);
            StoreTransform(destination, destinationOffset, destinationStep, 4, a0 - a2 + b4, round);
            StoreTransform(destination, destinationOffset, destinationStep, 5, a1 - a3 + a2 - b3, round);
            StoreTransform(destination, destinationOffset, destinationStep, 6, a1 + a3 - a2 - b2, round);
            StoreTransform(destination, destinationOffset, destinationStep, 7, a0 + a2 - b0, round);
        }
    }

    private static int MultiplyIdct(int coefficient, int value)
    {
        return unchecked(coefficient * value) >> 11;
    }

    private static void StoreTransform(
        Span<int> destination,
        int offset,
        int step,
        int index,
        int value,
        bool round)
    {
        destination[offset + index * step] = round
            ? unchecked(value + 0x7f) >> 8
            : value;
    }

    private static void GetVisibleRegion(
        int planeLength,
        int width,
        int height,
        int stride,
        int x,
        int y,
        int side,
        out int columns,
        out int rows)
    {
        ValidatePlane(planeLength, width, height, stride, "destination");
        if ((uint)x >= (uint)width || (uint)y >= (uint)height)
        {
            throw new InvalidDataException(
                $"Bink block origin ({x},{y}) lies outside a {width}x{height} plane.");
        }

        columns = Math.Min(side, width - x);
        rows = Math.Min(side, height - y);
    }

    private static void ValidatePlane(
        int planeLength,
        int width,
        int height,
        int stride,
        string parameterName)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Plane width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Plane height must be positive.");
        }

        if (stride < width)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"Plane stride {stride} is smaller than its width {width}.");
        }

        var requiredLength = (long)(height - 1) * stride + width;
        if (requiredLength > planeLength)
        {
            throw new ArgumentException(
                $"The {parameterName} plane has {planeLength} bytes; its geometry needs {requiredLength}.",
                parameterName);
        }
    }

    private static void RequireCoefficientIndex(int coefficient)
    {
        if ((uint)coefficient >= BlockArea)
        {
            throw new InvalidDataException(
                $"Bink coefficient index {coefficient} is outside an 8x8 block.");
        }
    }

    private static void RequireBlock<T>(ReadOnlySpan<T> block, string parameterName)
    {
        if (block.Length < BlockArea)
        {
            throw new ArgumentException("A Bink block needs 64 entries.", parameterName);
        }
    }

    private static void RequireBlock<T>(Span<T> block, string parameterName)
    {
        RequireBlock((ReadOnlySpan<T>)block, parameterName);
    }
}