/*
 * Copyright (c) 2026 Stitchuuuu <stitchuuuu@icloud.com>
 * C# adaptation copyright (c) 2026 slfx77
 *
 * Adapted from granny-ro-js src/igc-idwt.js at revision
 * 955189e060bf38270cbc3ea8cba610e98c7f62dc:
 * https://github.com/Stitchuuuu/granny-ro-js
 * SPDX-License-Identifier: MIT
 */

namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>
///     Reconstructs one resolution of an old Granny 2 Bink signed-16 wavelet plane.
///     This transform owns neither entropy decoding nor conversion of planes into colors.
/// </summary>
internal static class Gr2BinkWavelet
{
    private const int SmallestWaveletSide = 16;
    private const int FlipSize = 8;

    /// <summary>
    ///     Reconstructs <paramref name="output" /> in place using a separate scratch plane.
    ///     Pitch is measured in signed-16 elements, not bytes. Width and height must be positive
    ///     even values; the optional mask suppresses high-band contributions for zero rows.
    ///     The caller retains both arrays. Cancellation can leave a partially transformed plane.
    /// </summary>
    public static void Transform(
        short[] output,
        int pitch,
        int width,
        int height,
        byte[]? rowMask,
        short[] temp,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(temp);
        token.ThrowIfCancellationRequested();
        if (width < 2 || (width & 1) != 0 || height < 2 || (height & 1) != 0 || pitch < width ||
            (long)pitch * (height + 2L) > int.MaxValue)
        {
            throw new InvalidDataException("Granny Bink wavelet dimensions and pitch are invalid.");
        }

        // Widen before multiplying: malformed dimensions must not wrap into an admitted extent.
        long extent = (long)(height - 1) * pitch + width;
        if (extent > output.Length || extent > temp.Length || (rowMask is not null && rowMask.Length < height))
        {
            throw new InvalidDataException("Granny Bink wavelet buffers do not contain the requested plane.");
        }

        if (ReferenceEquals(output, temp))
        {
            throw new ArgumentException("The Granny Bink wavelet scratch plane must be separate from its output.", nameof(temp));
        }

        int rowStart = height <= FlipSize + 8 ? height : FlipSize + 4;
        int rowsRemaining = height - rowStart;
        int columnStart = 0;
        int columnsRemaining = height;

        TransformRows(temp, output, pitch, width, rowMask, 0, rowStart, token);
        do
        {
            int next = columnsRemaining <= FlipSize + 4 ? columnsRemaining : FlipSize;
            TransformColumns(output, temp, pitch, width, height, columnStart, next, token);
            columnStart += next;
            columnsRemaining -= next;

            if (rowsRemaining != 0)
            {
                next = rowsRemaining <= FlipSize + 4 ? rowsRemaining : FlipSize;
                TransformRows(temp, output, pitch, width, rowMask, rowStart, next, token);
                rowStart += next;
                rowsRemaining -= next;
            }
        }
        while (columnsRemaining != 0);
    }

    /// <summary>Interleaves each row's low and high bands using mirrored wavelet windows or the small-width Haar kernel.</summary>
    private static void TransformRows(
        short[] destination,
        short[] source,
        int pitch,
        int width,
        byte[]? rowMask,
        int startY,
        int rowCount,
        CancellationToken token)
    {
        if (width < SmallestWaveletSide)
        {
            TransformHaarRows(destination, source, pitch, width, rowMask, startY, rowCount, token);
            return;
        }

        // These windows belong to this call, so independent decodes can run concurrently.
        Span<int> low = stackalloc int[7];
        Span<int> high = stackalloc int[8];
        int halfWidth = width / 2;
        for (int y = startY; y < startY + rowCount; y++)
        {
            token.ThrowIfCancellationRequested();
            int row = y * pitch;
            int lowInput = row;
            int highInput = row + halfWidth;
            int lowEnd = highInput;
            int output = row;
            int next = 1;
            bool hasHigh = rowMask is null || rowMask[y] != 0;

            low[1] = source[lowInput];
            low[0] = low[2] = source[lowInput + 1];
            low[3] = source[lowInput + 2];
            low[4] = source[lowInput + 3];
            low[5] = source[lowInput + 4];
            low[6] = source[lowInput + 5];
            lowInput += 6;

            high[2] = source[highInput];
            high[3] = source[highInput + 1];
            high[4] = source[highInput + 2];
            high[5] = source[highInput + 3];
            high[6] = source[highInput + 4];
            high[7] = source[highInput + 5];
            high[0] = high[3];
            high[1] = high[2];
            highInput += 6;

            // The scalar window is the reference's unrolled four-pair kernel with the
            // same refill order. The last window reflects low and high bands differently.
            for (int x = 0; x < halfWidth; x++)
            {
                if (lowInput == lowEnd)
                {
                    lowInput -= next;
                    highInput -= next + next;
                    next = -next;
                }

                WritePair(destination, output, output + 1, low, high, hasHigh);
                output += 2;

                for (int i = 0; i < low.Length - 1; i++)
                {
                    low[i] = low[i + 1];
                }

                low[^1] = source[lowInput];
                lowInput += next;
                if (hasHigh)
                {
                    for (int i = 0; i < high.Length - 1; i++)
                    {
                        high[i] = high[i + 1];
                    }

                    high[^1] = source[highInput];
                    highInput += next;
                }
            }
        }
    }

    /// <summary>Combines alternating low and high rows while retaining the neighboring rows required by the next slice.</summary>
    private static void TransformColumns(
        short[] destination,
        short[] source,
        int pitch,
        int width,
        int height,
        int startY,
        int rowCount,
        CancellationToken token)
    {
        if (height < SmallestWaveletSide)
        {
            TransformHaarColumns(destination, source, pitch, width, startY, rowCount, token);
            return;
        }

        // Use the reference's scalar column kernel for every column. Each dispatcher
        // slice has at most twelve rows, so a four-/five-element sliding window suffices.
        Span<int> low = stackalloc int[4];
        Span<int> high = stackalloc int[5];
        int pairPitch = checked(pitch * 2);
        for (int x = 0; x < width; x++)
        {
            token.ThrowIfCancellationRequested();
            int output = startY * pitch + x;
            int lowInput = x;
            int highInput = pitch + x;
            // The marker is never dereferenced; keep it wide for padded final rows.
            long lowEnd = (long)pitch * height + x;
            int next = pairPitch;
            if (startY != 0)
            {
                lowInput += (startY / 2 - 1) * pairPitch;
                highInput += (startY / 2 - 2) * pairPitch;
                for (int i = 0; i < low.Length; i++)
                {
                    low[i] = source[lowInput];
                    lowInput += next;
                }

                for (int i = 0; i < high.Length; i++)
                {
                    high[i] = source[highInput];
                    highInput += next;
                }
            }
            else
            {
                low[1] = source[lowInput];
                lowInput += next;
                low[0] = low[2] = source[lowInput];
                lowInput += next;
                low[3] = source[lowInput];
                lowInput += next;
                high[1] = high[2] = source[highInput];
                highInput += next;
                high[0] = high[3] = source[highInput];
                highInput += next;
                high[4] = source[highInput];
                highInput += next;
            }

            for (int y = 0; y < rowCount / 2; y++)
            {
                if (lowInput == lowEnd)
                {
                    lowInput -= next;
                    highInput -= next + next;
                    next = -next;
                }

                WritePair(destination, output, output + pitch, low, high, hasHigh: true);
                output += pairPitch;
                for (int i = 0; i < low.Length - 1; i++)
                {
                    low[i] = low[i + 1];
                }

                low[^1] = source[lowInput];
                for (int i = 0; i < high.Length - 1; i++)
                {
                    high[i] = high[i + 1];
                }

                high[^1] = source[highInput];
                lowInput += next;
                highInput += next;
            }
        }
    }

    /// <summary>Applies the reversible lifting coefficients and stores one wrapped signed-16 even/odd pair.</summary>
    private static void WritePair(
        short[] destination,
        int evenIndex,
        int oddIndex,
        ReadOnlySpan<int> low,
        ReadOnlySpan<int> high,
        bool hasHigh)
    {
        long even = (long)low[1] * 51674 - (low[0] + low[2]) * 2667;
        long odd = (long)(low[1] + low[2]) * 27400 - (low[0] + low[3]) * 4230;
        if (hasHigh)
        {
            even -= (high[0] + high[3]) * 1563;
            even += (high[1] + high[2]) * 24733;
            odd -= high[2] * 55882;
            odd -= (high[0] + high[4]) * 2479;
            odd += (high[1] + high[3]) * 7250;
        }

        destination[evenIndex] = RoundToShort(even);
        destination[oddIndex] = RoundToShort(odd);
    }

    /// <summary>Preserves the reference's wide lifting sum, signed-32 rounding sign, and signed-16 destination wrapping.</summary>
    private static short RoundToShort(long value)
    {
        // JavaScript preserves the wide sum, but its arithmetic shift first converts
        // that sum to signed 32 bits. Division truncates toward zero; storage wraps S16.
        int sign = unchecked((int)value) >> 31;
        return unchecked((short)((value + (32767 ^ sign)) / 65536));
    }

    /// <summary>Interleaves narrow-row bands, copying masked low values directly without the signed rounding adjustment.</summary>
    private static void TransformHaarRows(
        short[] destination,
        short[] source,
        int pitch,
        int width,
        byte[]? rowMask,
        int startY,
        int rowCount,
        CancellationToken token)
    {
        int halfWidth = width / 2;
        for (int y = startY; y < startY + rowCount; y++)
        {
            token.ThrowIfCancellationRequested();
            int row = y * pitch;
            bool hasHigh = rowMask is null || rowMask[y] != 0;
            for (int x = 0; x < halfWidth; x++)
            {
                int low = source[row + x];
                if (!hasHigh)
                {
                    destination[row + x * 2] = (short)low;
                    destination[row + x * 2 + 1] = (short)low;
                    continue;
                }

                int high = source[row + halfWidth + x];
                destination[row + x * 2] = RoundHaar(low * 2 + high);
                destination[row + x * 2 + 1] = RoundHaar(low * 2 - high);
            }
        }
    }

    /// <summary>Reconstructs small-height planes from alternating low and high rows.</summary>
    private static void TransformHaarColumns(
        short[] destination,
        short[] source,
        int pitch,
        int width,
        int startY,
        int rowCount,
        CancellationToken token)
    {
        int pairPitch = checked(pitch * 2);
        for (int x = 0; x < width; x++)
        {
            token.ThrowIfCancellationRequested();
            int index = startY * pitch + x;
            for (int y = 0; y < rowCount / 2; y++)
            {
                int low = source[index];
                int high = source[index + pitch];
                destination[index] = RoundHaar(low * 2 + high);
                destination[index + pitch] = RoundHaar(low * 2 - high);
                index += pairPitch;
            }
        }
    }

    /// <summary>Truncates the signed Haar half-value after the reference's sign-dependent adjustment.</summary>
    private static short RoundHaar(int value) => unchecked((short)((value + (1 ^ (value >> 31))) / 2));
}
