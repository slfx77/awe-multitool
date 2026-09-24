// Copyright (c) 2026 Stitchuuuu <stitchuuuu@icloud.com>
// SPDX-License-Identifier: MIT
using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny.Textures;

/// <summary>Decodes either Granny Bink entropy revision into four levels of signed wavelet coefficients.</summary>
/// <remarks>Adapted from granny-ro-js; see NOTICE.md. Every encoded stream has an independent checked span.
/// Coefficients intentionally wrap to signed sixteen bits; predictor state retains the original integer precision.</remarks>
internal static class Gr2BinkPlane
{
    private static readonly int[] ExtraLiteralLengths = [128, 256, 512, 1024];
    private static readonly int[] ExtraZeroLengths = [512, 1024, 2048, 3072];

    /// <summary>Decodes one plane's declared streams into an already bounded full-resolution plane.</summary>
    /// <param name="source">Remaining encoded image bytes starting at this plane's two length words.</param>
    /// <param name="output">Owned sixteen-bit plane, width times height elements.</param>
    /// <param name="width">Positive padded width divisible by sixteen.</param>
    /// <param name="height">Positive padded height divisible by sixteen.</param>
    /// <param name="rowMask">Optional first-plane zero-row flags, one per full-resolution row.</param>
    /// <param name="token">Cancellation checked across bands, rows and entropy operations.</param>
    /// <param name="newer">Selects the newer byte range coder and frozen cumulative-frequency model.</param>
    /// <returns>The exact declared byte count, including the two length words.</returns>
    /// <exception cref="InvalidDataException">A length, bitstream, alphabet or coefficient context is invalid.</exception>
    internal static int Decode(ReadOnlyMemory<byte> source, short[] output, int width, int height,
        byte[]? rowMask, CancellationToken token, bool newer = false)
    {
        token.ThrowIfCancellationRequested();
        if (source.Length < 8) throw new InvalidDataException("Granny Bink plane header is truncated.");
        var arithmeticLength = BinaryPrimitives.ReadUInt32LittleEndian(source.Span);
        var rawLength = BinaryPrimitives.ReadUInt32LittleEndian(source.Span[4..]);
        var total = 8L + arithmeticLength + rawLength;
        if (arithmeticLength < 4 || rawLength < 4 || (arithmeticLength & 3) != 0 || (rawLength & 3) != 0 ||
            total > source.Length)
            throw new InvalidDataException("Granny Bink plane stream lengths are invalid.");
        if (width <= 0 || height <= 0 || (width & 15) != 0 || (height & 15) != 0 ||
            (long)width * height != output.Length || rowMask is not null && rowMask.Length != height)
            throw new ArgumentException("Granny Bink coefficient dimensions do not match their buffers.");
        IGr2BinkRangeDecoder arithmetic = newer
            ? new Gr2Bink1RangeDecoder(source.Slice(8, (int)arithmeticLength), token)
            : new Gr2BinkRangeDecoder(source.Slice(8, (int)arithmeticLength), token);
        var raw = new Gr2BinkBits(source.Slice(8 + (int)arithmeticLength, (int)rawLength), token);
        DecodeLow(arithmetic, raw, output, width * 16, width >> 4, height >> 4, token);
        for (var level = 4; level >= 1; level--)
        {
            token.ThrowIfCancellationRequested();
            var bandWidth = width >> level;
            var bandHeight = height >> level;
            var verticalOffset = width << (level - 1);
            var pitch = width << level;
            DecodeHigh(arithmetic, raw, output, bandWidth, pitch, bandWidth, bandHeight, token);
            DecodeHigh(arithmetic, raw, output, verticalOffset, pitch, bandWidth, bandHeight, token);
            DecodeHigh(arithmetic, raw, output, bandWidth + verticalOffset, pitch, bandWidth, bandHeight, token);
        }
        if (rowMask is not null)
        {
            var zeros = arithmetic.GetValue(height + 1);
            for (var row = 0; row < height; row++)
            {
                token.ThrowIfCancellationRequested();
                if (arithmetic.Get(height) >= zeros)
                {
                    rowMask[row] = 1;
                    arithmetic.Remove(zeros, height - zeros, height);
                }
                else
                {
                    rowMask[row] = 0;
                    arithmetic.Remove(0, zeros, height);
                }
            }
        }
        return (int)total;
    }

    /// <summary>Expands the coarsest band using the encoded first value and horizontal/vertical prediction.</summary>
    private static void DecodeLow(IGr2BinkRangeDecoder arithmetic, Gr2BinkBits raw, short[] output,
        int pitch, int width, int height, CancellationToken token)
    {
        if (raw.Get(1) != 0)
        {
            Fill(output, 0, pitch, width, height, raw.Get(16), token);
            return;
        }
        var maximum = raw.Get(16);
        if (maximum >= 8192) throw new InvalidDataException("Granny Bink coefficient alphabet exceeds its limit.");
        var count = maximum + 1;
        var model = CreateModel(arithmetic, maximum, count);
        var position = 0;
        var previous = (int)unchecked((short)raw.Get(16));
        output[position++] = (short)previous;
        for (var x = 1; x < width; x++)
        {
            previous += SignedValue(model, arithmetic, raw, count);
            output[position++] = unchecked((short)previous);
        }
        for (var row = 1; row < height; row++)
        {
            token.ThrowIfCancellationRequested();
            position += pitch - width;
            var above = position - pitch;
            previous = SignedValue(model, arithmetic, raw, count) + output[above++];
            output[position++] = unchecked((short)previous);
            for (var x = 1; x < width; x++)
            {
                previous = SignedValue(model, arithmetic, raw, count) + (previous + output[above++]) / 2;
                output[position++] = unchecked((short)previous);
            }
        }
    }

    /// <summary>Expands one high-frequency band with context-dependent literals and bounded zero runs.</summary>
    private static void DecodeHigh(IGr2BinkRangeDecoder arithmetic, Gr2BinkBits raw, short[] output,
        int position, int pitch, int width, int height, CancellationToken token)
    {
        var quantization = raw.Get(16);
        if (raw.Get(1) != 0)
        {
            Fill(output, position, pitch, width, height, unchecked((short)raw.Get(16)) * quantization, token);
            return;
        }
        var maximum = raw.Get(16);
        if (maximum >= 8192) throw new InvalidDataException("Granny Bink coefficient alphabet exceeds its limit.");
        var count = maximum + 1;
        var contexts = new IGr2BinkArithmeticModel[BitLevel(unchecked((uint)(maximum * quantization))) + 1];
        for (var index = 0; index < contexts.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            contexts[index] = CreateModel(arithmetic, maximum, count);
        }
        var literals = CreateModel(arithmetic, 63, 64);
        var zeros = CreateModel(arithmetic, 255, 256);
        var above = arithmetic.GetValue(count);
        if (above != 0) above = ApplySign(above, raw) * quantization;
        output[position] = unchecked((short)above);
        var aboveLeft = above;
        var previous = above;
        var from = position;
        position++;
        var rows = height;
        var remaining = width - 1;
        if (remaining == 0)
        {
            if (--rows == 0) return;
            remaining = width;
            position += pitch - width;
            from = position - pitch;
            above = output[from++];
            aboveLeft = previous = above;
        }
        var idle = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var literalLength = RunLength(literals, arithmetic, raw, 6);
            if (literalLength >= 60) literalLength = ExtraLiteralLengths[literalLength - 60];
            var zeroLength = RunLength(zeros, arithmetic, raw, 8);
            if (zeroLength >= 252) zeroLength = ExtraZeroLengths[zeroLength - 252] + 2;
            else if (zeroLength != 0) zeroLength += 2;
            if (literalLength == 0 && zeroLength == 0)
            {
                if (++idle > 64) throw new InvalidDataException("Granny Bink coefficient stream does not make progress.");
            }
            else idle = 0;
            while (literalLength > 0)
            {
                if (remaining <= 1)
                {
                    if (remaining != 0)
                    {
                        var average = (Math.Abs(previous * 2) + Math.Abs(aboveLeft) + Math.Abs(above)) / 4;
                        output[position++] = unchecked((short)(SignedValue(Context(contexts, average), arithmetic, raw, count) * quantization));
                        literalLength--;
                    }
                    if (--rows == 0) return;
                    remaining = width;
                    position += pitch - width;
                    from = position - pitch;
                    above = output[from++];
                    aboveLeft = previous = above;
                }
                else
                {
                    var aboveRight = output[from];
                    var average = (Math.Abs(previous) + Math.Abs(aboveLeft) + Math.Abs(above) + Math.Abs((int)aboveRight)) / 4;
                    var current = SignedValue(Context(contexts, average), arithmetic, raw, count) * quantization;
                    output[position++] = unchecked((short)current);
                    aboveLeft = above;
                    above = aboveRight;
                    previous = current;
                    from++;
                    remaining--;
                    literalLength--;
                }
            }
            while (zeroLength > 0)
            {
                token.ThrowIfCancellationRequested();
                if (zeroLength >= remaining)
                {
                    zeroLength -= remaining;
                    while (remaining-- > 0) output[position++] = 0;
                    if (--rows == 0) return;
                    remaining = width;
                    position += pitch - width;
                    from = position - pitch;
                    above = output[from++];
                    aboveLeft = previous = above;
                }
                else
                {
                    remaining -= zeroLength;
                    from += zeroLength;
                    do { output[position++] = 0; } while (--zeroLength > 0);
                    previous = 0;
                    above = output[from - 1];
                    aboveLeft = output[from - 2];
                }
            }
        }
    }

    /// <summary>Creates revision-specific adaptation over the selected entropy stream.</summary>
    private static IGr2BinkArithmeticModel CreateModel(IGr2BinkRangeDecoder arithmetic, int maximum, int count) =>
        arithmetic is Gr2Bink1RangeDecoder
            ? new Gr2Bink1ArithmeticModel(maximum, count)
            : new Gr2BinkArithmeticModel(maximum, count);

    /// <summary>Resolves a magnitude context while rejecting invalid coefficient history.</summary>
    private static IGr2BinkArithmeticModel Context(IGr2BinkArithmeticModel[] contexts, int average)
    {
        var index = BitLevel((uint)average);
        if ((uint)index >= (uint)contexts.Length)
            throw new InvalidDataException("Granny Bink coefficient context exceeds its alphabet.");
        return contexts[index];
    }

    /// <summary>Decodes a model symbol and its optional uniform escape, then its separate sign bit.</summary>
    private static int SignedValue(IGr2BinkArithmeticModel model, IGr2BinkRangeDecoder arithmetic, Gr2BinkBits raw, int count)
    {
        var value = model.Decompress(arithmetic);
        if ((value < 0))
        {
            var literal = arithmetic.GetValue(count);
            model.SetDecompressed(value, literal);
            value = literal;
        }
        return value == 0 ? 0 : ApplySign(value, raw);
    }

    /// <summary>Applies the encoded sign without changing a zero magnitude.</summary>
    private static int ApplySign(int value, Gr2BinkBits raw)
    {
        var sign = -raw.Get(1);
        return (value ^ sign) - sign;
    }

    /// <summary>Reads a bounded literal/zero-run symbol whose escapes use the independent raw stream.</summary>
    private static int RunLength(IGr2BinkArithmeticModel model, IGr2BinkRangeDecoder arithmetic, Gr2BinkBits raw, int bits)
    {
        var value = model.Decompress(arithmetic);
        if (value >= 0) return value;
        var length = raw.Get(bits);
        model.SetDecompressed(value, length);
        return length;
    }

    /// <summary>Computes the codec's capped magnitude-bit context, including the zero context.</summary>
    private static int BitLevel(uint value)
    {
        if (value == 0) return 0;
        return value >= 16384 ? 15 : 32 - System.Numerics.BitOperations.LeadingZeroCount(value);
    }

    /// <summary>Fills a strided subband while preserving signed-sixteen-bit coefficient wrapping.</summary>
    private static void Fill(short[] output, int offset, int pitch, int width, int height, int value, CancellationToken token)
    {
        for (var row = 0; row < height; row++)
        {
            token.ThrowIfCancellationRequested();
            output.AsSpan(offset + row * pitch, width).Fill(unchecked((short)value));
        }
    }
}
