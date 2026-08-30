using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

// BinkOracle — a developer-only oracle that decodes a Bink1 texture (the .grn 0303 payload, magic
// "BIKi") to a PNG by driving the game's own binkw32.dll. The codec is proprietary RAD Bink and stays
// black-box: this host only calls the shipped decoder, it does not reimplement or reverse it. The DLL
// is provided at run time and is never redistributed; decoded output is never committed. See README.md.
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

    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: BinkOracle <input.bik> <output.png> [--dll <binkw32.dll>] [--opaque]");
            return 2;
        }

        var input = args[0];
        var output = args[1];
        var forceOpaque = args.Contains("--opaque");
        var surface = Surface32;
        var dll = Environment.GetEnvironmentVariable("BINK_DLL");
        for (var i = 2; i < args.Length - 1; i++)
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

        var bink = BinkOpen(input, BinkAlpha | BinkNoSkip);
        if (bink == IntPtr.Zero)
        {
            Console.Error.WriteLine("BinkOpen failed: " + (Marshal.PtrToStringAnsi(BinkGetError()) ?? "unknown"));
            return 1;
        }

        try
        {
            // The BINK handle points at a struct whose first two u32s are Width and Height.
            var width = Marshal.ReadInt32(bink, 0);
            var height = Marshal.ReadInt32(bink, 4);
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192)
            {
                Console.Error.WriteLine($"implausible dimensions {width}x{height}");
                return 1;
            }

            BinkDoFrame(bink);   // decode the current (first) frame

            var buffer = Marshal.AllocHGlobal(width * height * 4);
            try
            {
                BinkCopyToBuffer(bink, buffer, width * 4, (uint)height, 0, 0, surface | CopyAll);
                var pixels = new byte[width * height * 4];
                Marshal.Copy(buffer, pixels, 0, pixels.Length);
                BgraToRgba(pixels, forceOpaque);
                File.WriteAllBytes(output, EncodePng(width, height, pixels));
                Console.WriteLine($"decoded {width}x{height} -> {output}");
                return 0;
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

    /// <summary>BinkCopyToBuffer writes BGRA; glTF/PNG want RGBA. Swap in place, opaque if asked or if the alpha plane is empty.</summary>
    private static void BgraToRgba(byte[] pixels, bool forceOpaque)
    {
        var anyAlpha = false;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            anyAlpha |= pixels[i + 3] != 0;
        }

        if (forceOpaque || !anyAlpha)
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 0xFF;
            }
        }
    }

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
