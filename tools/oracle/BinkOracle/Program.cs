using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

// BinkOracle — a developer-only oracle that decodes a Bink1 texture (the .grn 0303 payload, magic
// "BIKi") to a PNG by driving the game's own binkw32.dll. This oracle treats the proprietary RAD
// runtime as a black box: it only calls the shipped decoder, and does not reimplement or reverse that
// DLL. AweMultitool's separate in-process decoder is LGPL-attributed and never links to this host or
// DLL. The DLL is provided at run time and is never redistributed; decoded output is never committed.
// See README.md.
//
// Run 32-bit (binkw32.dll is x86), e.g.:
//   "C:\Program Files (x86)\dotnet\dotnet.exe" BinkOracle.dll <input.bik> <output.png> --dll <binkw32.dll>

internal static class Program
{
    // BinkOpen flags and BinkCopyToBuffer surface selectors — Bink1 API constants.
    private const uint BinkAlpha = 0x00100000;   // decode the alpha plane when the texture carries one
    private const uint BinkNoSkip = 0x08000000;  // never drop a frame; always fully decode
    private const uint Surface32 = 3;            // 32-bit BGRA output (Bink1 BINKSURFACE32)
    private const uint CopyAll = 0x80000000;     // copy the whole frame, not a dirty-rect subset
    private const int BinkHeaderSize = 40;
    private const int MaximumFramedInput = 64 * 1024 * 1024;

    private static int Main(string[] args)
    {
        var framed = args.Contains("--framed");
        if (!framed && args.Length < 2)
        {
            PrintUsage();
            return 2;
        }

        var forceOpaque = args.Contains("--opaque");
        var surface = Surface32;
        var dll = Environment.GetEnvironmentVariable("BINK_DLL");
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--dll")
            {
                dll = args[i + 1];
            }
            else if (args[i] == "--surface")
            {
                surface = uint.Parse(args[i + 1]);
            }
        }

        if (dll is null || !File.Exists(dll))
        {
            Console.Error.WriteLine("binkw32.dll not found — pass --dll <path> or set BINK_DLL. The DLL ships with the game; it is not committed here.");
            return 2;
        }

        var dllHandle = NativeLibrary.Load(dll);
        NativeLibrary.SetDllImportResolver(
            typeof(Program).Assembly, (name, _, _) => name == "binkw32" ? dllHandle : IntPtr.Zero);

        if (framed)
        {
            return RunFramed(surface, forceOpaque);
        }

        var input = args[0];
        var output = args[1];
        try
        {
            var decoded = Decode(input, surface, forceOpaque);
            File.WriteAllBytes(output, EncodePng(decoded.Width, decoded.Height, decoded.Rgba));
            Console.WriteLine($"decoded {decoded.Width}x{decoded.Height} -> {output}");
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            Console.Error.WriteLine($"Bink decode failed: {error.Message}");
            return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine(
            "usage: BinkOracle <input.bik> <output.png> [--dll <binkw32.dll>] [--opaque]");
        Console.Error.WriteLine(
            "   or: BinkOracle --framed --dll <binkw32.dll> [--opaque]");
    }

    private static DecodedBink Decode(string input, uint surface, bool forceOpaque)
    {
        var header = ReadHeader(input);
        var bink = BinkOpen(input, (header.HasAlpha ? BinkAlpha : 0) | BinkNoSkip);
        if (bink == IntPtr.Zero)
        {
            throw new InvalidDataException(
                "BinkOpen failed: " + (Marshal.PtrToStringAnsi(BinkGetError()) ?? "unknown"));
        }

        try
        {
            // The BINK handle points at a struct whose first two u32s are Width and Height.
            var width = Marshal.ReadInt32(bink, 0);
            var height = Marshal.ReadInt32(bink, 4);
            if (width != header.Width || height != header.Height)
            {
                throw new InvalidDataException(
                    $"decoder reported {width}x{height}, but the BIK header declares " +
                    $"{header.Width}x{header.Height}.");
            }

            BinkDoFrame(bink);   // decode the current (first) frame

            var rgba = new byte[checked(width * height * 4)];
            var buffer = Marshal.AllocHGlobal(rgba.Length);
            try
            {
                BinkCopyToBuffer(bink, buffer, width * 4, (uint)height, 0, 0, surface | CopyAll);
                Marshal.Copy(buffer, rgba, 0, rgba.Length);
                BgraToRgba(rgba, forceOpaque || !header.HasAlpha);
                return new DecodedBink(width, height, rgba);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            BinkClose(bink);
        }
    }

    private static int RunFramed(uint surface, bool forceOpaque)
    {
        var input = Console.OpenStandardInput();
        var output = Console.OpenStandardOutput();
        var tempPath = Path.Combine(
            Path.GetTempPath(), $"awe-bink-oracle-{Environment.ProcessId}-{Guid.NewGuid():N}.bik");

        try
        {
            while (TryReadFramedPayload(input, out var payload))
            {
                try
                {
                    File.WriteAllBytes(tempPath, payload);
                    var decoded = Decode(tempPath, surface, forceOpaque);
                    WriteFramedResponse(output, 0, decoded.Width, decoded.Height, decoded.Rgba);
                }
                catch (Exception error) when (error is IOException or InvalidDataException)
                {
                    Console.Error.WriteLine(error.Message);
                    WriteFramedResponse(output, 1, 0, 0, []);
                }
            }

            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            Console.Error.WriteLine($"framed Bink oracle failed: {error.Message}");
            return 1;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static bool TryReadFramedPayload(Stream input, out byte[] payload)
    {
        payload = [];
        Span<byte> lengthBytes = stackalloc byte[4];
        var first = input.ReadByte();
        if (first < 0)
        {
            return false;
        }

        lengthBytes[0] = (byte)first;
        input.ReadExactly(lengthBytes[1..]);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(lengthBytes);
        if (length is < BinkHeaderSize or > MaximumFramedInput)
        {
            throw new InvalidDataException(
                $"framed payload length {length} is outside {BinkHeaderSize}..{MaximumFramedInput}.");
        }

        payload = new byte[length];
        input.ReadExactly(payload);
        return true;
    }

    private static void WriteFramedResponse(
        Stream output, uint status, int width, int height, ReadOnlySpan<byte> rgba)
    {
        Span<byte> response = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(response, status);
        BinaryPrimitives.WriteUInt32LittleEndian(response[4..], checked((uint)width));
        BinaryPrimitives.WriteUInt32LittleEndian(response[8..], checked((uint)height));
        BinaryPrimitives.WriteUInt32LittleEndian(response[12..], checked((uint)rgba.Length));
        output.Write(response);
        output.Write(rgba);
        output.Flush();
    }

    /// <summary>
    /// BinkCopyToBuffer writes BGRA; glTF/PNG want RGBA. A stream without an alpha plane is made
    /// opaque. An alpha-bearing stream is never inferred from its pixel values: all-zero alpha is a
    /// valid fully transparent image and must survive unless <c>--opaque</c> was explicitly passed.
    /// </summary>
    private static void BgraToRgba(byte[] pixels, bool forceOpaque)
    {
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        }

        if (forceOpaque)
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 0xFF;
            }
        }
    }

    private static BinkHeader ReadHeader(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < BinkHeaderSize)
        {
            throw new InvalidDataException("header is truncated.");
        }

        Span<byte> header = stackalloc byte[BinkHeaderSize];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual("BIKi"u8))
        {
            throw new InvalidDataException("expected a BIKi stream.");
        }

        // Bink's file-size word excludes the magic and the size word itself.
        var declaredLength = checked((long)BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8);
        if (declaredLength != stream.Length)
        {
            throw new InvalidDataException(
                $"declared length is {declaredLength}, but the input is {stream.Length} bytes.");
        }

        var frameCount = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        if (frameCount != 1)
        {
            throw new InvalidDataException(
                $"expected the Granny texture's single frame, but the header declares {frameCount}.");
        }

        var widthValue = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        var heightValue = BinaryPrimitives.ReadUInt32LittleEndian(header[24..]);
        if (widthValue is 0 or > 8192 || heightValue is 0 or > 8192)
        {
            throw new InvalidDataException(
                $"implausible dimensions {widthValue}x{heightValue}.");
        }

        var hasAlpha = (BinaryPrimitives.ReadUInt32LittleEndian(header[36..]) & BinkAlpha) != 0;
        return new BinkHeader((int)widthValue, (int)heightValue, hasAlpha);
    }

    private sealed record BinkHeader(int Width, int Height, bool HasAlpha);

    private sealed record DecodedBink(int Width, int Height, byte[] Rgba);

    // --- binkw32.dll (Bink1) entry points, stdcall, name-decorated by argument byte count ---

    [DllImport("binkw32", EntryPoint = "_BinkOpen@8", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    private static extern IntPtr BinkOpen(string name, uint flags);

    [DllImport("binkw32", EntryPoint = "_BinkDoFrame@4", CallingConvention = CallingConvention.StdCall)]
    private static extern int BinkDoFrame(IntPtr bink);

    [DllImport("binkw32", EntryPoint = "_BinkCopyToBuffer@28", CallingConvention = CallingConvention.StdCall)]
    private static extern int BinkCopyToBuffer(
        IntPtr bink, IntPtr dest, int destPitch, uint destHeight, uint destX, uint destY, uint flags);

    [DllImport("binkw32", EntryPoint = "_BinkClose@4", CallingConvention = CallingConvention.StdCall)]
    private static extern void BinkClose(IntPtr bink);

    [DllImport("binkw32", EntryPoint = "_BinkGetError@0", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr BinkGetError();

    // --- minimal RGBA PNG encoder (no image dependency) ---

    private static byte[] EncodePng(int width, int height, byte[] rgba)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        WriteBigEndian(ihdr, 0, (uint)width);
        WriteBigEndian(ihdr, 4, (uint)height);
        ihdr[8] = 8;   // bit depth
        ihdr[9] = 6;   // colour type RGBA
        WriteChunk(output, "IHDR", ihdr);

        var stride = (width * 4) + 1;
        var filtered = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            filtered[y * stride] = 0;   // filter type: none
            Array.Copy(rgba, y * width * 4, filtered, (y * stride) + 1, width * 4);
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(filtered);
        }

        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, (uint)data.Length);
        stream.Write(length);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        var crc = Crc32(typeBytes, data);
        var crcBytes = new byte[4];
        WriteBigEndian(crcBytes, 0, crc);
        stream.Write(crcBytes);
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var part in new[] { first, second })
        {
            foreach (var b in part)
            {
                crc ^= b;
                for (var k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
                }
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
