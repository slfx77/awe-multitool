// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Authors a real ASE input and an independent tight RGBA16 DDS companion for registered conversion.</summary>
internal sealed class AseRgba16DdsConversionFixture
{
    /// <summary>Retains exact source bytes and paths without acquiring a source or output owner.</summary>
    /// <param name="root">The caller-owned fixture directory.</param><param name="model">The original UTF-8 ASE.</param>
    /// <param name="dds">The original independently authored DDS.</param>
    private AseRgba16DdsConversionFixture(string root, byte[] model, byte[] dds)
    {
        Root = root;
        ModelBytes = model;
        DdsBytes = dds;
    }

    /// <summary>The caller-owned source directory, separate from exported output.</summary>
    internal string Root { get; }
    /// <summary>The explicit input whose name has no recovered game class-table binding.</summary>
    internal string ModelPath => Path.Combine(Root, "__rgba16_conversion_fixture__.ase");
    /// <summary>The exact source-relative companion named by the ASE material.</summary>
    internal string TexturePath => Path.Combine(Root, "wide.dds");
    /// <summary>The original model bytes, retained to detect accidental source rewriting.</summary>
    internal byte[] ModelBytes { get; }
    /// <summary>The original DDS header and partial mip-chain bytes.</summary>
    internal byte[] DdsBytes { get; }

    /// <summary>Creates a tiny textured ASE using the existing strict-source fixture and a literal DDS header.</summary>
    /// <param name="root">A directory retired by the caller's existing test-directory owner.</param>
    /// <param name="format">The literal DXGI identity: 11 is UNORM and 10 is unsupported floating-point.</param>
    /// <param name="token">The fixture-write lifetime.</param>
    /// <returns>Exact source evidence for the real registered reader and writer.</returns>
    internal static async Task<AseRgba16DdsConversionFixture> CreateAsync(string root, int format,
        CancellationToken token)
    {
        var model = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(textured: true, bitmap: "wide.dds"));
        var fixture = new AseRgba16DdsConversionFixture(root, model, Dds(format));
        Directory.CreateDirectory(root);
        await File.WriteAllBytesAsync(fixture.ModelPath, model, token);
        await File.WriteAllBytesAsync(fixture.TexturePath, fixture.DdsBytes, token);
        return fixture;
    }

    /// <summary>Verifies both original inputs after execution without relying on a production hash or decoder.</summary>
    /// <param name="token">The verification-read lifetime.</param>
    /// <returns>Completion after checking every source byte.</returns>
    internal async Task AssertUnchangedAsync(CancellationToken token)
    {
        Assert.Equal(ModelBytes, await File.ReadAllBytesAsync(ModelPath, token));
        Assert.Equal(DdsBytes, await File.ReadAllBytesAsync(TexturePath, token));
    }

    /// <summary>Builds a straight-alpha 4×4 surface plus distinct authored 2×2 mip, with no generated 1×1 tail.</summary>
    /// <param name="format">The literal DXGI identity, independent of production DDS constants.</param>
    /// <returns>Tight little-endian RGBA words with adjacent low bits and hidden transparent RGB.</returns>
    private static byte[] Dds(int format)
    {
        var bytes = new byte[148 + (16 + 4) * 8];
        "DDS "u8.CopyTo(bytes);
        Put(bytes, 4, 124); Put(bytes, 8, 0x2100f); Put(bytes, 12, 4); Put(bytes, 16, 4); Put(bytes, 20, 32);
        Put(bytes, 28, 2); Put(bytes, 76, 32); Put(bytes, 80, 4); Put(bytes, 84, 0x30315844);
        Put(bytes, 108, 0x401008); Put(bytes, 128, (uint)format); Put(bytes, 132, 3);
        Put(bytes, 140, 1); Put(bytes, 144, 1);
        var offset = 148;
        foreach (var pixel in NativeGlbRgba16DdsFixture.BasePixels.Concat(NativeGlbRgba16DdsFixture.MipPixels))
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), pixel.R);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 2), pixel.G);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 4), pixel.B);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 6), pixel.A);
            offset += 8;
        }
        return bytes;
    }

    /// <summary>Writes one literal field without invoking any production image writer.</summary>
    /// <param name="bytes">The owned fixture header.</param><param name="offset">The fixed field offset.</param>
    /// <param name="value">The literal little-endian value.</param>
    private static void Put(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
}
