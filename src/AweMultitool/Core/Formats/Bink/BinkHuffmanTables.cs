/*
 * Bink video decoder tables
 * Copyright (C) 2009 Konstantin Shishkov
 * C# adaptation copyright (c) 2026 slfx77
 * Modified for JimmyPCTool on 2026-08-31.
 *
 * This file is part of FFmpeg.
 *
 * FFmpeg is free software; you can redistribute it and/or
 * modify it under the terms of the GNU Lesser General Public
 * License as published by the Free Software Foundation; either
 * version 2.1 of the License, or (at your option) any later version.
 *
 * FFmpeg is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
 * Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public
 * License along with FFmpeg; if not, write to the Free Software
 * Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA 02110-1301 USA
 *
 * The fixed Huffman codewords and lengths below are transcribed from
 * FFmpeg libavcodec/binkdata.h at revision
 * 818cecc6e1afab932cf4d40ef0d7b8cd40311a17.
 *
 * SPDX-License-Identifier: LGPL-2.1-or-later
 */

namespace AweMultitool.Core.Formats.Bink;

internal static class BinkHuffmanTables
{
    private static readonly byte[] CodesArray = Convert.FromHexString(
        "000102030405060708090A0B0C0D0E0F" +
        "0001030507090B0D0F131517191B1D1F" +
        "0002010905150D1D03130B1B07170F1F" +
        "0002060109050D1D03130B1B07170F1F" +
        "000402060109050D03130B1B07170F1F" +
        "0004020A060E0109050D030B07170F1F" +
        "00020A060E0109050D030B1B07170F1F" +
        "00010503130B1B3B072717370F2F1F3F" +
        "000103130B2B1B3B072717370F2F1F3F" +
        "0001050D03130B1B072717370F2F1F3F" +
        "000201050D03130B1B0717370F2F1F3F" +
        "000109050D03130B1B0717370F2F1F3F" +
        "00020103130B1B3B072717370F2F1F3F" +
        "00010503072717370F4F2F6F1F5F3F7F" +
        "00010503071737770F4F2F6F1F5F3F7F" +
        "0002010503072717370F2F6F1F5F3F7F");

    private static readonly byte[] LengthsArray = Convert.FromHexString(
        "04040404040404040404040404040404" +
        "01040505050505050505050505050505" +
        "02020404050505050505050505050505" +
        "02030304040405050505050505050505" +
        "03030303040404040505050505050505" +
        "03030404040404040404040405050505" +
        "02040404040404040404050505050505" +
        "01030305050506060606060606060606" +
        "01020505060606060606060606060606" +
        "01030404050505050606060606060606" +
        "02020304040505050505060606060606" +
        "01040404040505050505060606060606" +
        "02020205050506060606060606060606" +
        "01030303060606060707070707070707" +
        "01030303050607070707070707070707" +
        "02020303030606060606070707070707");

    public static ReadOnlySpan<byte> Codes => CodesArray;

    public static ReadOnlySpan<byte> Lengths => LengthsArray;
}
