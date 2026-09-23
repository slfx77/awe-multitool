/*
 * Bink video Huffman descriptor decoder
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

/// <summary>
///     One of Bink1's fixed nibble Huffman trees together with the per-plane leaf permutation.
/// </summary>
internal sealed class BinkHuffmanTree
{
    private const int SymbolCount = 16;
    private const int MaximumCodeLength = 7;

    private readonly byte[] _symbols;

    private BinkHuffmanTree(int treeNumber, byte[] symbols)
    {
        TreeNumber = treeNumber;
        _symbols = symbols;
    }

    public int TreeNumber { get; }

    public ReadOnlySpan<byte> Symbols => _symbols;

    /// <summary>Reads the fixed-tree selector and the encoded leaf permutation.</summary>
    public static BinkHuffmanTree Read(BinkBitReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var treeNumber = (int)reader.GetBits(4);
        if (treeNumber == 0)
        {
            return new BinkHuffmanTree(treeNumber, IdentitySymbols());
        }

        return reader.GetBit() != 0
            ? new BinkHuffmanTree(treeNumber, ReadExplicitPermutation(reader))
            : new BinkHuffmanTree(treeNumber, ReadShuffledPermutation(reader));
    }

    /// <summary>Decodes one nibble and applies this tree's leaf permutation.</summary>
    public byte Decode(BinkBitReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var tableOffset = TreeNumber * SymbolCount;
        var codes = BinkHuffmanTables.Codes;
        var lengths = BinkHuffmanTables.Lengths;
        uint code = 0;

        for (var length = 1; length <= MaximumCodeLength; length++)
        {
            code |= (uint)reader.GetBit() << (length - 1);
            for (var symbol = 0; symbol < SymbolCount; symbol++)
            {
                var tableIndex = tableOffset + symbol;
                if (lengths[tableIndex] == length && codes[tableIndex] == code)
                {
                    return _symbols[symbol];
                }
            }
        }

        throw new InvalidDataException($"The Bink Huffman tree {TreeNumber} contains no code for the next bits.");
    }

    private static byte[] ReadExplicitPermutation(BinkBitReader reader)
    {
        // The encoded three-bit field is the number of explicit leaves minus one.
        var explicitCount = (int)reader.GetBits(3) + 1;
        var symbols = new byte[SymbolCount];
        Span<bool> used = stackalloc bool[SymbolCount];
        used.Clear();

        for (var i = 0; i < explicitCount; i++)
        {
            var symbol = (byte)reader.GetBits(4);
            if (used[symbol])
            {
                throw new InvalidDataException(
                    $"Bink Huffman leaf {symbol} occurs more than once in an explicit permutation.");
            }

            symbols[i] = symbol;
            used[symbol] = true;
        }

        var destination = explicitCount;
        for (byte symbol = 0; symbol < SymbolCount; symbol++)
        {
            if (!used[symbol])
            {
                symbols[destination++] = symbol;
            }
        }

        if (destination != SymbolCount)
        {
            throw new InvalidDataException("The Bink Huffman leaf description is not a permutation.");
        }

        return symbols;
    }

    private static byte[] ReadShuffledPermutation(BinkBitReader reader)
    {
        var depth = (int)reader.GetBits(2);
        var source = IdentitySymbols();
        var destination = new byte[SymbolCount];

        for (var level = 0; level <= depth; level++)
        {
            var listSize = 1 << level;
            for (var offset = 0; offset < SymbolCount; offset += listSize * 2)
            {
                Merge(reader, source, destination, offset, listSize);
            }

            (source, destination) = (destination, source);
        }

        return source;
    }

    private static void Merge(
        BinkBitReader reader,
        byte[] source,
        byte[] destination,
        int offset,
        int listSize)
    {
        var left = offset;
        var leftEnd = offset + listSize;
        var right = leftEnd;
        var rightEnd = right + listSize;
        var output = offset;

        while (left < leftEnd && right < rightEnd)
        {
            destination[output++] = reader.GetBit() == 0
                ? source[left++]
                : source[right++];
        }

        while (left < leftEnd)
        {
            destination[output++] = source[left++];
        }

        while (right < rightEnd)
        {
            destination[output++] = source[right++];
        }
    }

    private static byte[] IdentitySymbols()
    {
        var symbols = new byte[SymbolCount];
        for (byte symbol = 0; symbol < SymbolCount; symbol++)
        {
            symbols[symbol] = symbol;
        }

        return symbols;
    }
}