/*
 * Bink video entropy bundles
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
///     Stateful BIKi entropy bundles. Each bundle may decode values for several block rows at once, so
///     unread entries survive calls to <see cref="ReadRow" /> and a zero count permanently ends only that
///     bundle. Bundle semantics follow the public MultimediaWiki Bink description, with count and mode
///     behavior checked against the BIKi corpus and the pinned reference implementation above.
/// </summary>
internal sealed class BinkBundles
{
    private const int MaximumPlaneWidth = 65_536;
    private const int MaximumBundleEntryCount = (1 << 20) - 1;

    private static readonly int[] BlockRepeatLengths = { 4, 8, 12, 32 };

    private readonly ValueBundle<byte> _blockTypes;

    private readonly BinkHuffmanTree _blockTypeTree;
    private readonly BinkHuffmanTree[] _colorHighTrees;
    private readonly BinkHuffmanTree _colorLowTree;
    private readonly ValueBundle<byte> _colors;
    private readonly ValueBundle<short> _interDc;
    private readonly ValueBundle<short> _intraDc;
    private readonly ValueBundle<sbyte> _motionX;
    private readonly BinkHuffmanTree _motionXTree;
    private readonly ValueBundle<sbyte> _motionY;
    private readonly BinkHuffmanTree _motionYTree;
    private readonly ValueBundle<byte> _patterns;
    private readonly BinkHuffmanTree _patternTree;
    private readonly ValueBundle<byte> _runs;
    private readonly BinkHuffmanTree _runTree;
    private readonly ValueBundle<byte> _subBlockTypes;
    private readonly BinkHuffmanTree _subBlockTypeTree;
    private bool _faulted;

    private int _lastColorHighNibble;

    private BinkBundles(
        BundleWidths widths,
        BinkHuffmanTree blockTypeTree,
        BinkHuffmanTree subBlockTypeTree,
        BinkHuffmanTree[] colorHighTrees,
        BinkHuffmanTree colorLowTree,
        BinkHuffmanTree patternTree,
        BinkHuffmanTree motionXTree,
        BinkHuffmanTree motionYTree,
        BinkHuffmanTree runTree)
    {
        _blockTypes = new ValueBundle<byte>("block type", widths.BlockTypes);
        _subBlockTypes = new ValueBundle<byte>("sub-block type", widths.SubBlockTypes);
        _colors = new ValueBundle<byte>("color", widths.Colors);
        _patterns = new ValueBundle<byte>("pattern", widths.Patterns);
        _motionX = new ValueBundle<sbyte>("horizontal motion", widths.Motion);
        _motionY = new ValueBundle<sbyte>("vertical motion", widths.Motion);
        _intraDc = new ValueBundle<short>("intra DC", widths.Dc);
        _interDc = new ValueBundle<short>("inter DC", widths.Dc);
        _runs = new ValueBundle<byte>("run", widths.Runs);

        _blockTypeTree = blockTypeTree;
        _subBlockTypeTree = subBlockTypeTree;
        _colorHighTrees = colorHighTrees;
        _colorLowTree = colorLowTree;
        _patternTree = patternTree;
        _motionXTree = motionXTree;
        _motionYTree = motionYTree;
        _runTree = runTree;
    }

    /// <summary>Reads all per-plane Huffman descriptions and prepares empty bundle caches.</summary>
    public static BinkBundles Initialize(BinkBitReader reader, int width, int blockWidth)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var widths = BundleWidths.Create(width, blockWidth);

        // Bundle descriptors occur in source order. Color has sixteen context trees followed by its
        // low-nibble tree; the two DC sources have no Huffman descriptor.
        var blockTypeTree = BinkHuffmanTree.Read(reader);
        var subBlockTypeTree = BinkHuffmanTree.Read(reader);
        var colorHighTrees = new BinkHuffmanTree[16];
        for (var i = 0; i < colorHighTrees.Length; i++)
        {
            colorHighTrees[i] = BinkHuffmanTree.Read(reader);
        }

        var colorLowTree = BinkHuffmanTree.Read(reader);
        var patternTree = BinkHuffmanTree.Read(reader);
        var motionXTree = BinkHuffmanTree.Read(reader);
        var motionYTree = BinkHuffmanTree.Read(reader);
        var runTree = BinkHuffmanTree.Read(reader);

        return new BinkBundles(
            widths,
            blockTypeTree,
            subBlockTypeTree,
            colorHighTrees,
            colorLowTree,
            patternTree,
            motionXTree,
            motionYTree,
            runTree);
    }

    /// <summary>
    ///     Refills each exhausted bundle in bitstream order. Bundles with unread entries or a terminal
    ///     zero count consume no bits.
    /// </summary>
    public void ReadRow(BinkBitReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        EnsureUsable();

        try
        {
            ReadBlockTypes(reader, _blockTypes, _blockTypeTree);
            ReadBlockTypes(reader, _subBlockTypes, _subBlockTypeTree);
            ReadColors(reader);
            ReadPatterns(reader);
            ReadMotionValues(reader, _motionX, _motionXTree);
            ReadMotionValues(reader, _motionY, _motionYTree);
            ReadDcValues(reader, _intraDc, false);
            ReadDcValues(reader, _interDc, true);
            ReadRuns(reader);
        }
        catch (InvalidDataException)
        {
            _faulted = true;
            throw;
        }
    }

    public byte BlockType()
    {
        return Take(_blockTypes);
    }

    public byte SubBlockType()
    {
        return Take(_subBlockTypes);
    }

    public byte Color()
    {
        return Take(_colors);
    }

    public byte Pattern()
    {
        return Take(_patterns);
    }

    public sbyte MotionX()
    {
        return Take(_motionX);
    }

    public sbyte MotionY()
    {
        return Take(_motionY);
    }

    public short IntraDc()
    {
        return Take(_intraDc);
    }

    public short InterDc()
    {
        return Take(_interDc);
    }

    public byte Run()
    {
        return Take(_runs);
    }

    private static void ReadBlockTypes(
        BinkBitReader reader,
        ValueBundle<byte> bundle,
        BinkHuffmanTree tree)
    {
        if (!bundle.TryBeginRefill(reader, out var count))
        {
            return;
        }

        var values = new byte[count];
        if (reader.GetBit() != 0)
        {
            Array.Fill(values, (byte)reader.GetBits(4));
            bundle.CompleteRefill(values);
            return;
        }

        byte last = 0;
        for (var destination = 0; destination < values.Length;)
        {
            var value = tree.Decode(reader);
            if (value < 12)
            {
                last = value;
                values[destination++] = value;
                continue;
            }

            var repeat = BlockRepeatLengths[value - 12];
            if (repeat > values.Length - destination)
            {
                throw new InvalidDataException(
                    $"A Bink block-type repeat of {repeat} values exceeds its {count}-entry bundle.");
            }

            Array.Fill(values, last, destination, repeat);
            destination += repeat;
        }

        bundle.CompleteRefill(values);
    }

    private void ReadColors(BinkBitReader reader)
    {
        if (!_colors.TryBeginRefill(reader, out var count))
        {
            return;
        }

        var values = new byte[count];
        if (reader.GetBit() != 0)
        {
            Array.Fill(values, ReadColor(reader));
        }
        else
        {
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = ReadColor(reader);
            }
        }

        _colors.CompleteRefill(values);
    }

    private byte ReadColor(BinkBitReader reader)
    {
        _lastColorHighNibble = _colorHighTrees[_lastColorHighNibble].Decode(reader);
        var lowNibble = _colorLowTree.Decode(reader);
        return (byte)((_lastColorHighNibble << 4) | lowNibble);
    }

    private void ReadPatterns(BinkBitReader reader)
    {
        if (!_patterns.TryBeginRefill(reader, out var count))
        {
            return;
        }

        var values = new byte[count];
        for (var i = 0; i < values.Length; i++)
        {
            var lowNibble = _patternTree.Decode(reader);
            var highNibble = _patternTree.Decode(reader);
            values[i] = (byte)(lowNibble | (highNibble << 4));
        }

        _patterns.CompleteRefill(values);
    }

    private static void ReadMotionValues(
        BinkBitReader reader,
        ValueBundle<sbyte> bundle,
        BinkHuffmanTree tree)
    {
        if (!bundle.TryBeginRefill(reader, out var count))
        {
            return;
        }

        var values = new sbyte[count];
        if (reader.GetBit() != 0)
        {
            Array.Fill(values, ReadSignedNibble(reader, tree, true));
        }
        else
        {
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = ReadSignedNibble(reader, tree, false);
            }
        }

        bundle.CompleteRefill(values);
    }

    private static sbyte ReadSignedNibble(BinkBitReader reader, BinkHuffmanTree tree, bool raw)
    {
        var magnitude = raw ? (int)reader.GetBits(4) : tree.Decode(reader);
        if (magnitude != 0 && reader.GetBit() != 0)
        {
            magnitude = -magnitude;
        }

        return checked((sbyte)magnitude);
    }

    private static void ReadDcValues(
        BinkBitReader reader,
        ValueBundle<short> bundle,
        bool signedInitialValue)
    {
        if (!bundle.TryBeginRefill(reader, out var count))
        {
            return;
        }

        var values = new short[count];
        var current = signedInitialValue
            ? reader.GetSignedMarker(10)
            : (int)reader.GetBits(11);
        values[0] = (short)current;

        for (var destination = 1; destination < values.Length;)
        {
            var groupLength = Math.Min(8, values.Length - destination);
            var deltaBits = (int)reader.GetBits(4);
            if (deltaBits == 0)
            {
                Array.Fill(values, (short)current, destination, groupLength);
                destination += groupLength;
                continue;
            }

            for (var i = 0; i < groupLength; i++)
            {
                current += reader.GetSignedMarker(deltaBits);
                if (current is < short.MinValue or > short.MaxValue)
                {
                    throw new InvalidDataException($"A Bink DC delta produced the out-of-range value {current}.");
                }

                values[destination++] = (short)current;
            }
        }

        bundle.CompleteRefill(values);
    }

    private void ReadRuns(BinkBitReader reader)
    {
        if (!_runs.TryBeginRefill(reader, out var count))
        {
            return;
        }

        var values = new byte[count];
        if (reader.GetBit() != 0)
        {
            Array.Fill(values, (byte)reader.GetBits(4));
        }
        else
        {
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = _runTree.Decode(reader);
            }
        }

        _runs.CompleteRefill(values);
    }

    private T Take<T>(ValueBundle<T> bundle)
    {
        EnsureUsable();
        return bundle.Take();
    }

    private void EnsureUsable()
    {
        if (_faulted)
        {
            throw new InvalidDataException("The Bink bundle set cannot be reused after a failed refill.");
        }
    }

    private sealed class ValueBundle<T>
    {
        private readonly int _countBitWidth;
        private readonly string _name;
        private int _pendingCount;
        private int _position;
        private bool _terminal;

        private T[] _values = Array.Empty<T>();

        public ValueBundle(string name, int countBitWidth)
        {
            _name = name;
            _countBitWidth = countBitWidth;
        }

        public bool TryBeginRefill(BinkBitReader reader, out int count)
        {
            if (_pendingCount != 0)
            {
                throw new InvalidOperationException($"The Bink {_name} bundle already has a refill in progress.");
            }

            if (_terminal || _position < _values.Length)
            {
                count = 0;
                return false;
            }

            var encodedCount = reader.GetBits(_countBitWidth);
            if (encodedCount == 0)
            {
                _values = Array.Empty<T>();
                _position = 0;
                _terminal = true;
                count = 0;
                return false;
            }

            if (encodedCount > MaximumBundleEntryCount)
            {
                throw new InvalidDataException(
                    $"The Bink {_name} bundle declares {encodedCount} entries; " +
                    $"the safety limit is {MaximumBundleEntryCount}.");
            }

            count = (int)encodedCount;
            _pendingCount = count;
            return true;
        }

        public void CompleteRefill(T[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (_pendingCount == 0 || values.Length != _pendingCount)
            {
                throw new InvalidOperationException(
                    $"The Bink {_name} bundle completed with an unexpected entry count.");
            }

            _values = values;
            _position = 0;
            _pendingCount = 0;
        }

        public T Take()
        {
            if (_pendingCount != 0)
            {
                throw new InvalidDataException($"The Bink {_name} bundle has an incomplete refill.");
            }

            if (_position >= _values.Length)
            {
                var reason = _terminal ? "has ended" : "is empty; ReadRow must refill it";
                throw new InvalidDataException($"The Bink {_name} bundle {reason}.");
            }

            return _values[_position++];
        }
    }

    private readonly record struct BundleWidths(
        int BlockTypes,
        int SubBlockTypes,
        int Colors,
        int Patterns,
        int Motion,
        int Dc,
        int Runs)
    {
        public static BundleWidths Create(int width, int blockWidth)
        {
            if (width is <= 0 or > MaximumPlaneWidth)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(width),
                    width,
                    $"A Bink plane width must be between 1 and {MaximumPlaneWidth} pixels.");
            }

            var expectedBlockWidth = (width + 7) / 8;
            if (blockWidth != expectedBlockWidth)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(blockWidth),
                    blockWidth,
                    $"A {width}-pixel Bink plane requires {expectedBlockWidth} 8x8 blocks per row.");
            }

            var alignedWidth = (Math.Max(width, 8) + 7) & ~7;
            var blockCountWidth = CountBitWidth((alignedWidth >> 3) + 511L);
            return new BundleWidths(
                blockCountWidth,
                CountBitWidth((alignedWidth >> 4) + 511L),
                CountBitWidth((long)blockWidth * 64 + 511),
                CountBitWidth((long)blockWidth * 8 + 511),
                blockCountWidth,
                blockCountWidth,
                CountBitWidth((long)blockWidth * 48 + 511));
        }

        private static int CountBitWidth(long value)
        {
            var width = 0;
            do
            {
                width++;
                value >>= 1;
            } while (value != 0);

            return width;
        }
    }
}