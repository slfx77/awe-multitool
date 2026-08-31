using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Granny2Oracle — a developer-only differential oracle for the proprietary compression embedded
// in the game's granny2.dll. It calls the shipped runtime and does not reimplement either codec.
// Run this AnyCPU assembly with the x86 dotnet host because all known game DLLs are PE32 x86.

internal static class Program
{
    private const int MaxBufferSize = 512 * 1024 * 1024;
    private const int MaxTextureDimension = 32_768;
    private const uint FrameSuccess = 0;
    private const uint FrameFailure = 1;

    private static readonly byte[] Gr2Magic =
    [
        0xB8, 0x67, 0xB0, 0xCA, 0xF8, 0x6D, 0xB1, 0x0F,
        0x84, 0x72, 0x8C, 0x7E, 0x5E, 0x19, 0x00, 0x1E,
    ];

    private static int Main(string[] args)
    {
        try
        {
            var options = Options.Parse(args);
            if (options.Help)
            {
                WriteUsage(Console.Out);
                return 0;
            }

            if (options.DllPath is null)
            {
                throw new UsageException(
                    "granny2.dll not specified — pass --dll <path> or set GRANNY2_DLL.");
            }

            EnsureX86Process();
            using var runtime = GrannyRuntime.Load(options.DllPath);

            if (options.Padding)
            {
                RunPadding(runtime, options.Format);
                return 0;
            }

            if (options.Framed)
            {
                RunFramed(runtime, Console.OpenStandardInput(), Console.OpenStandardOutput());
                return 0;
            }

            if (options.BinkFramed)
            {
                RunBinkFramed(runtime, Console.OpenStandardInput(), Console.OpenStandardOutput());
                return 0;
            }

            if (options.Bink)
            {
                RunBinkFile(runtime, options);
                return 0;
            }

            RunFileSection(runtime, options);
            return 0;
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine();
            WriteUsage(Console.Error);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Granny2Oracle: {ex.Message}");
            return 1;
        }
    }

    private static void RunPadding(GrannyRuntime runtime, int? requestedFormat)
    {
        int[] formats = requestedFormat is int requested
            ? [requested]
            : runtime.Abi == GrannyAbi.SevenArgument
                ? [1]
                : [1, 2];

        foreach (var format in formats)
        {
            runtime.EnsureFormatSupported(format);
            Console.WriteLine(
                $"abi={runtime.AbiLabel} format={format} padding={runtime.GetPadding(format)}");
        }
    }

    private static void RunFileSection(GrannyRuntime runtime, Options options)
    {
        if (options.FilePath is null || options.Section is null || options.OutputPath is null)
        {
            throw new UsageException(
                "file mode requires --file <input.gr2> --section <index> --output <expanded.bin>.");
        }

        var inputPath = Path.GetFullPath(options.FilePath);
        var outputPath = Path.GetFullPath(options.OutputPath);
        var dllPath = Path.GetFullPath(options.DllPath!);
        if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dllPath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException("--output must not overwrite the input file or granny2.dll.");
        }

        var input = Gr2SectionInput.Read(inputPath, options.Section.Value);
        var expanded = runtime.Decompress(
            input.Format,
            input.CompressedBytes,
            input.Stop0,
            input.Stop1,
            input.Stop2);

        File.WriteAllBytes(outputPath, expanded);
        var hash = Convert.ToHexString(SHA256.HashData(expanded)).ToLowerInvariant();
        Console.WriteLine(
            $"decompressed section {options.Section.Value} with {runtime.AbiLabel}: " +
            $"{input.CompressedBytes.Length} -> {expanded.Length} bytes, sha256={hash}, " +
            $"output={outputPath}");
    }

    private static void RunFramed(GrannyRuntime runtime, Stream input, Stream output)
    {
        // Request, little-endian:
        //   u32 format, compressedSize, stop0, stop1, stop2; compressedSize bytes
        // Response, little-endian:
        //   u32 status, expandedSize; expandedSize bytes when status == 0
        Span<byte> header = stackalloc byte[20];
        Span<byte> response = stackalloc byte[8];
        while (TryReadFrameHeader(input, header))
        {
            var format = ReadFrameInt32(header, 0, "format");
            var compressedSize = ReadFrameSize(header, 4, "compressed size");
            var stop0 = ReadFrameInt32(header, 8, "stop0");
            var stop1 = ReadFrameInt32(header, 12, "stop1");
            var stop2 = ReadFrameSize(header, 16, "stop2");

            var compressed = new byte[compressedSize];
            input.ReadExactly(compressed);

            try
            {
                var expanded = runtime.Decompress(format, compressed, stop0, stop1, stop2);
                WriteResponseHeader(response, FrameSuccess, expanded.Length);
                output.Write(response);
                output.Write(expanded);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"frame failed: {ex.Message}");
                WriteResponseHeader(response, FrameFailure, 0);
                output.Write(response);
            }

            output.Flush();
        }
    }

    private static void RunBinkFile(GrannyRuntime runtime, Options options)
    {
        if (options.InputPath is null || options.OutputPath is null ||
            options.Width is null || options.Height is null || options.SubFormat is null)
        {
            throw new UsageException(
                "Bink mode requires --input <pixels.bin> --width <n> --height <n> " +
                "--subformat <0..7> --output <rgba.bin>.");
        }

        var inputPath = Path.GetFullPath(options.InputPath);
        var outputPath = Path.GetFullPath(options.OutputPath);
        var dllPath = Path.GetFullPath(options.DllPath!);
        if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dllPath, outputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException("--output must not overwrite the input payload or granny2.dll.");
        }

        var payload = ReadBoundedFile(inputPath, "Bink payload");
        var rgba = runtime.DecompressBinkTexture(
            options.Width.Value,
            options.Height.Value,
            checked((uint)options.SubFormat.Value),
            payload);

        File.WriteAllBytes(outputPath, rgba);
        var hash = Convert.ToHexString(SHA256.HashData(rgba)).ToLowerInvariant();
        Console.WriteLine(
            $"decompressed Bink texture with {runtime.AbiLabel} " +
            $"({runtime.BinkAbiLabel}): " +
            $"{options.Width.Value}x{options.Height.Value}, subformat={options.SubFormat.Value}, " +
            $"{payload.Length} -> {rgba.Length} RGBA bytes, sha256={hash}, output={outputPath}");
    }

    private static void RunBinkFramed(GrannyRuntime runtime, Stream input, Stream output)
    {
        // Request, little-endian:
        //   u32 width, height, subformat, payloadSize; payloadSize bytes
        // Response, little-endian:
        //   u32 status, rgbaSize; rgbaSize bytes when status == 0
        Span<byte> header = stackalloc byte[16];
        Span<byte> response = stackalloc byte[8];
        while (TryReadFrameHeader(input, header))
        {
            var width = ReadFrameInt32(header, 0, "width");
            var height = ReadFrameInt32(header, 4, "height");
            var subFormat = ReadFrameInt32(header, 8, "subformat");
            var payloadSize = ReadFrameSize(header, 12, "payload size");

            var payload = new byte[payloadSize];
            input.ReadExactly(payload);

            try
            {
                var rgba = runtime.DecompressBinkTexture(
                    width, height, checked((uint)subFormat), payload);
                WriteResponseHeader(response, FrameSuccess, rgba.Length);
                output.Write(response);
                output.Write(rgba);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Bink frame failed: {ex.Message}");
                WriteResponseHeader(response, FrameFailure, 0);
                output.Write(response);
            }

            output.Flush();
        }
    }

    private static byte[] ReadBoundedFile(string path, string description)
    {
        var length = new FileInfo(path).Length;
        if (length <= 0 || length > MaxBufferSize)
        {
            throw new InvalidDataException(
                $"{description} size must be between 1 and {MaxBufferSize}");
        }

        return File.ReadAllBytes(path);
    }

    private static bool TryReadFrameHeader(Stream input, Span<byte> header)
    {
        var first = input.ReadByte();
        if (first < 0)
        {
            return false;
        }

        header[0] = (byte)first;
        input.ReadExactly(header[1..]);
        return true;
    }

    private static int ReadFrameInt32(ReadOnlySpan<byte> header, int offset, string name)
    {
        var value = BinaryPrimitives.ReadUInt32LittleEndian(header[offset..]);
        if (value > int.MaxValue)
        {
            throw new InvalidDataException($"frame {name} exceeds Int32.MaxValue");
        }

        return (int)value;
    }

    private static int ReadFrameSize(ReadOnlySpan<byte> header, int offset, string name)
    {
        var value = ReadFrameInt32(header, offset, name);
        if (value == 0 || value > MaxBufferSize)
        {
            throw new InvalidDataException(
                $"frame {name} must be between 1 and {MaxBufferSize}");
        }

        return value;
    }

    private static void WriteResponseHeader(Span<byte> response, uint status, int expandedSize)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(response, status);
        BinaryPrimitives.WriteUInt32LittleEndian(response[4..], checked((uint)expandedSize));
    }

    private static void EnsureX86Process()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X86)
        {
            throw new UsageException(
                "the shipped granny2.dll files are x86. Run Granny2Oracle.dll with the x86 " +
                @"host, normally C:\Program Files (x86)\dotnet\dotnet.exe.");
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new UsageException("the shipped granny2.dll requires Windows.");
        }
    }

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("Granny2Oracle — developer-only black-box Granny 2 decompression oracle");
        writer.WriteLine();
        writer.WriteLine("usage:");
        writer.WriteLine("  Granny2Oracle --dll <granny2.dll> --padding [--format 1|2]");
        writer.WriteLine("  Granny2Oracle --dll <granny2.dll> --file <input.gr2> --section <n> --output <expanded.bin>");
        writer.WriteLine("  Granny2Oracle --dll <granny2.dll> --framed");
        writer.WriteLine("  Granny2Oracle --dll <granny2.dll> --bink --input <pixels.bin> --width <n> --height <n> --subformat <0..7> --output <rgba.bin>");
        writer.WriteLine("  Granny2Oracle --dll <granny2.dll> --bink-framed");
        writer.WriteLine();
        writer.WriteLine("GRANNY2_DLL may supply the DLL path. Run with the x86 dotnet host.");
    }

    private sealed record Options(
        string? DllPath,
        bool Padding,
        bool Framed,
        bool Bink,
        bool BinkFramed,
        int? Format,
        string? FilePath,
        string? InputPath,
        int? Section,
        string? OutputPath,
        int? Width,
        int? Height,
        int? SubFormat,
        bool Help)
    {
        public static Options Parse(string[] args)
        {
            string? dll = Environment.GetEnvironmentVariable("GRANNY2_DLL");
            string? file = null;
            string? input = null;
            string? output = null;
            int? section = null;
            int? format = null;
            int? width = null;
            int? height = null;
            int? subFormat = null;
            var padding = false;
            var framed = false;
            var bink = false;
            var binkFramed = false;
            var help = false;

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--dll":
                        dll = ReadValue(args, ref i, "--dll");
                        break;
                    case "--padding":
                        padding = true;
                        break;
                    case "--framed":
                        framed = true;
                        break;
                    case "--bink":
                        bink = true;
                        break;
                    case "--bink-framed":
                        binkFramed = true;
                        break;
                    case "--format":
                        format = ParseNonNegativeInt(ReadValue(args, ref i, "--format"), "format");
                        break;
                    case "--file":
                        file = ReadValue(args, ref i, "--file");
                        break;
                    case "--section":
                        section = ParseNonNegativeInt(ReadValue(args, ref i, "--section"), "section");
                        break;
                    case "--input":
                        input = ReadValue(args, ref i, "--input");
                        break;
                    case "--output":
                    case "--out":
                        output = ReadValue(args, ref i, args[i]);
                        break;
                    case "--width":
                        width = ParseNonNegativeInt(ReadValue(args, ref i, "--width"), "width");
                        break;
                    case "--height":
                        height = ParseNonNegativeInt(ReadValue(args, ref i, "--height"), "height");
                        break;
                    case "--subformat":
                        subFormat = ParseNonNegativeInt(
                            ReadValue(args, ref i, "--subformat"), "subformat");
                        break;
                    case "--help":
                    case "-h":
                    case "/?":
                        help = true;
                        break;
                    default:
                        throw new UsageException($"unknown argument: {args[i]}");
                }
            }

            var modeCount =
                (padding ? 1 : 0) +
                (framed ? 1 : 0) +
                (bink ? 1 : 0) +
                (binkFramed ? 1 : 0) +
                (file is not null ? 1 : 0);
            if (!help && modeCount != 1)
            {
                throw new UsageException(
                    "choose exactly one of --padding, --framed, --file, --bink, or --bink-framed.");
            }

            if (!padding && format is not null)
            {
                throw new UsageException(
                    "--format is only valid with --padding; frames and files carry their format.");
            }

            if ((framed || binkFramed) &&
                (section is not null || output is not null || input is not null ||
                 width is not null || height is not null || subFormat is not null))
            {
                throw new UsageException("framed modes take their request fields from standard input.");
            }

            if (!bink &&
                (input is not null || width is not null || height is not null || subFormat is not null))
            {
                throw new UsageException(
                    "--input, --width, --height, and --subformat are only valid with --bink.");
            }

            return new Options(
                dll, padding, framed, bink, binkFramed, format, file, input, section, output,
                width, height, subFormat, help);
        }

        private static string ReadValue(string[] args, ref int index, string option)
        {
            if (++index >= args.Length)
            {
                throw new UsageException($"{option} requires a value");
            }

            return args[index];
        }

        private static int ParseNonNegativeInt(string text, string name)
        {
            if (!int.TryParse(text, out var value) || value < 0)
            {
                throw new UsageException($"{name} must be a non-negative integer");
            }

            return value;
        }
    }

    private sealed record Gr2SectionInput(
        int Format,
        int Stop0,
        int Stop1,
        int Stop2,
        byte[] CompressedBytes)
    {
        private const int SectionRecordSize = 44;

        public static Gr2SectionInput Read(string path, int sectionIndex)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 0x58 || stream.Length > uint.MaxValue)
            {
                throw new InvalidDataException("input is not a supported Granny 2 container size");
            }

            Span<byte> header = stackalloc byte[0x58];
            stream.ReadExactly(header);
            if (!header[..Gr2Magic.Length].SequenceEqual(Gr2Magic))
            {
                throw new InvalidDataException(
                    "input does not have the little-endian Granny 2 magic");
            }

            var headerFormat = BinaryPrimitives.ReadUInt32LittleEndian(header[0x14..]);
            var version = BinaryPrimitives.ReadUInt32LittleEndian(header[0x20..]);
            if (headerFormat != 0 || version != 6)
            {
                throw new InvalidDataException(
                    $"unsupported Granny 2 header format/version {headerFormat}/{version}");
            }

            var declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(header[0x24..]);
            if (declaredSize != stream.Length)
            {
                throw new InvalidDataException(
                    $"declared file size {declaredSize} does not match length {stream.Length}");
            }

            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(header[0x10..]);
            var sectionTableOffset = checked(
                0x20u + BinaryPrimitives.ReadUInt32LittleEndian(header[0x2C..]));
            var sectionCount = BinaryPrimitives.ReadUInt32LittleEndian(header[0x30..]);
            var sectionTableEnd = checked(sectionTableOffset + (sectionCount * SectionRecordSize));
            if (headerSize < 0x58 ||
                sectionTableOffset < 0x58 ||
                sectionCount is 0 or > 4096 ||
                sectionTableEnd != headerSize ||
                headerSize > stream.Length)
            {
                throw new InvalidDataException("invalid Granny 2 section table");
            }

            if ((uint)sectionIndex >= sectionCount)
            {
                throw new InvalidDataException(
                    $"section {sectionIndex} is out of range; file has {sectionCount} sections");
            }

            var recordOffset = checked(sectionTableOffset + ((uint)sectionIndex * SectionRecordSize));
            stream.Position = recordOffset;
            Span<byte> record = stackalloc byte[SectionRecordSize];
            stream.ReadExactly(record);

            var format = CheckedInt32(record, 0, "compression format");
            if (format is not (1 or 2))
            {
                throw new InvalidDataException(
                    $"section {sectionIndex} is not compressed (format {format})");
            }

            var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(record[4..]);
            var dataSize = CheckedSize(record, 8, "compressed size");
            var expandedSize = CheckedSize(record, 12, "expanded size");
            var stop0 = CheckedInt32(record, 20, "first16Bit");
            var stop1 = CheckedInt32(record, 24, "first8Bit");
            ValidateStops(stop0, stop1, expandedSize);

            if (dataOffset < headerSize ||
                (ulong)dataOffset + (uint)dataSize > (ulong)stream.Length)
            {
                throw new InvalidDataException("compressed section data is outside the file");
            }

            var compressed = new byte[dataSize];
            stream.Position = dataOffset;
            stream.ReadExactly(compressed);
            return new Gr2SectionInput(format, stop0, stop1, expandedSize, compressed);
        }

        private static int CheckedInt32(ReadOnlySpan<byte> bytes, int offset, string name)
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
            if (value > int.MaxValue)
            {
                throw new InvalidDataException($"{name} exceeds Int32.MaxValue");
            }

            return (int)value;
        }

        private static int CheckedSize(ReadOnlySpan<byte> bytes, int offset, string name)
        {
            var value = CheckedInt32(bytes, offset, name);
            if (value <= 0 || value > MaxBufferSize)
            {
                throw new InvalidDataException($"{name} must be between 1 and {MaxBufferSize}");
            }

            return value;
        }
    }

    private enum GrannyAbi
    {
        SevenArgument,
        EightArgument,
    }

    private sealed class GrannyRuntime : IDisposable
    {
        private const string Decompress7Name = "_GrannyDecompressData@28";
        private const string Decompress8Name = "_GrannyDecompressData@32";
        private const string PaddingName = "_GrannyGetCompressedBytesPaddingSize@4";
        private const string BinkDecompressName = "_GrannyBinkDecompressTexture@32";
        private const string BinkLayoutName = "_GrannyGetBinkPixelLayout@4";
        private const string CopyTextureImageName = "_GrannyCopyTextureImage@32";
        private const string Rgb888LayoutName = "GrannyRGB888PixelFormat";
        private const string Rgba8888LayoutName = "GrannyRGBA8888PixelFormat";
        private const uint BinkEncodeAlpha = 0x1;
        private const uint BinkKnownFlags = 0x7;
        private const int BinkSourcePadding = 4096;
        private const int BinkDestinationGuard = 4096;
        private const byte BinkGuardValue = 0xCD;
        private const int NativeTextureSize = 76;
        private const int NativeImageSize = 8;
        private const int NativeMipSize = 12;
        private const int NativeImageOffset = NativeTextureSize;
        private const int NativeMipOffset = NativeTextureSize + NativeImageSize;
        private const int NativeTextureGraphSize = NativeTextureSize + NativeImageSize + NativeMipSize;

        private readonly nint library;
        private readonly Decompress7? decompress7;
        private readonly Decompress8? decompress8;
        private readonly GetPaddingDelegate getPadding;
        private readonly BinkDecompressDelegate? binkDecompress;
        private readonly GetBinkLayoutDelegate? getBinkLayout;
        private readonly CopyTextureImageDelegate? copyTextureImage;
        private readonly nint rgb888Layout;
        private readonly nint rgba8888Layout;

        private GrannyRuntime(
            nint library,
            GrannyAbi abi,
            Decompress7? decompress7,
            Decompress8? decompress8,
            GetPaddingDelegate getPadding,
            BinkDecompressDelegate? binkDecompress,
            GetBinkLayoutDelegate? getBinkLayout,
            CopyTextureImageDelegate? copyTextureImage,
            nint rgb888Layout,
            nint rgba8888Layout)
        {
            this.library = library;
            Abi = abi;
            this.decompress7 = decompress7;
            this.decompress8 = decompress8;
            this.getPadding = getPadding;
            this.binkDecompress = binkDecompress;
            this.getBinkLayout = getBinkLayout;
            this.copyTextureImage = copyTextureImage;
            this.rgb888Layout = rgb888Layout;
            this.rgba8888Layout = rgba8888Layout;
        }

        public GrannyAbi Abi { get; }

        public string AbiLabel => Abi == GrannyAbi.SevenArgument
            ? "2.1-style/7-argument"
            : "2.4-style/8-argument";

        public string BinkAbiLabel => binkDecompress is not null
            ? "direct GrannyBinkDecompressTexture"
            : copyTextureImage is not null
                ? "GrannyCopyTextureImage fallback"
                : "unavailable";

        public static GrannyRuntime Load(string path)
        {
            var fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("granny2.dll not found", fullPath);
            }

            var handle = NativeLibrary.Load(fullPath);
            try
            {
                var has7 = NativeLibrary.TryGetExport(handle, Decompress7Name, out var address7);
                var has8 = NativeLibrary.TryGetExport(handle, Decompress8Name, out var address8);
                if (has7 == has8)
                {
                    throw new InvalidDataException(
                        "DLL must export exactly one known decompression ABI: " +
                        $"{Decompress7Name} or {Decompress8Name}");
                }

                if (!NativeLibrary.TryGetExport(handle, PaddingName, out var paddingAddress))
                {
                    throw new InvalidDataException($"DLL does not export {PaddingName}");
                }

                var padding =
                    Marshal.GetDelegateForFunctionPointer<GetPaddingDelegate>(paddingAddress);

                var hasBinkDecompress = NativeLibrary.TryGetExport(
                    handle, BinkDecompressName, out var binkDecompressAddress);
                var hasBinkLayout = NativeLibrary.TryGetExport(
                    handle, BinkLayoutName, out var binkLayoutAddress);
                if (hasBinkDecompress != hasBinkLayout)
                {
                    throw new InvalidDataException(
                        "DLL has an incomplete Granny Bink texture API; expected both " +
                        $"{BinkDecompressName} and {BinkLayoutName}");
                }

                var binkDecompress = hasBinkDecompress
                    ? Marshal.GetDelegateForFunctionPointer<BinkDecompressDelegate>(
                        binkDecompressAddress)
                    : null;
                var binkLayout = hasBinkLayout
                    ? Marshal.GetDelegateForFunctionPointer<GetBinkLayoutDelegate>(
                        binkLayoutAddress)
                    : null;

                var hasCopyTexture = NativeLibrary.TryGetExport(
                    handle, CopyTextureImageName, out var copyTextureAddress);
                var hasRgb888 = NativeLibrary.TryGetExport(
                    handle, Rgb888LayoutName, out var rgb888ExportAddress);
                var hasRgba8888 = NativeLibrary.TryGetExport(
                    handle, Rgba8888LayoutName, out var rgba8888ExportAddress);
                if (hasCopyTexture && (!hasRgb888 || !hasRgba8888))
                {
                    throw new InvalidDataException(
                        "DLL has an incomplete high-level texture API; expected " +
                        $"{CopyTextureImageName}, {Rgb888LayoutName}, and {Rgba8888LayoutName}");
                }

                var copyTexture = hasCopyTexture
                    ? Marshal.GetDelegateForFunctionPointer<CopyTextureImageDelegate>(
                        copyTextureAddress)
                    : null;
                var rgb888 = hasRgb888 ? Marshal.ReadIntPtr(rgb888ExportAddress) : 0;
                var rgba8888 = hasRgba8888 ? Marshal.ReadIntPtr(rgba8888ExportAddress) : 0;
                if (copyTexture is not null && (rgb888 == 0 || rgba8888 == 0))
                {
                    throw new InvalidDataException(
                        "DLL exported a null RGB888 or RGBA8888 pixel-layout pointer");
                }

                if (has7)
                {
                    var decompress = Marshal.GetDelegateForFunctionPointer<Decompress7>(address7);
                    return new GrannyRuntime(
                        handle,
                        GrannyAbi.SevenArgument,
                        decompress,
                        null,
                        padding,
                        binkDecompress,
                        binkLayout,
                        copyTexture,
                        rgb888,
                        rgba8888);
                }

                var decompress8 = Marshal.GetDelegateForFunctionPointer<Decompress8>(address8);
                return new GrannyRuntime(
                    handle,
                    GrannyAbi.EightArgument,
                    null,
                    decompress8,
                    padding,
                    binkDecompress,
                    binkLayout,
                    copyTexture,
                    rgb888,
                    rgba8888);
            }
            catch
            {
                NativeLibrary.Free(handle);
                throw;
            }
        }

        public int GetPadding(int format)
        {
            EnsureFormatSupported(format);
            var padding = getPadding(format);
            if (padding < 0 || padding > 4096)
            {
                throw new InvalidDataException(
                    $"runtime returned implausible padding {padding} for format {format}");
            }

            return padding;
        }

        public void EnsureFormatSupported(int format)
        {
            if (format is not (1 or 2))
            {
                throw new InvalidDataException(
                    $"unsupported compression format {format}; expected 1 or 2");
            }

            if (Abi == GrannyAbi.SevenArgument && format != 1)
            {
                throw new InvalidDataException(
                    "the 2.1-style 7-argument runtime supports Oodle0 (format 1) only");
            }
        }

        public byte[] Decompress(
            int format,
            byte[] compressed,
            int stop0,
            int stop1,
            int stop2)
        {
            EnsureFormatSupported(format);
            ValidateStops(stop0, stop1, stop2);
            if (compressed.Length == 0 || compressed.Length > MaxBufferSize)
            {
                throw new InvalidDataException(
                    $"compressed size must be between 1 and {MaxBufferSize}");
            }

            if (stop2 > MaxBufferSize)
            {
                throw new InvalidDataException($"expanded size exceeds {MaxBufferSize}");
            }

            var padding = GetPadding(format);
            var padded = new byte[checked(compressed.Length + padding)];
            compressed.CopyTo(padded, 0);
            var expanded = new byte[stop2];

            var compressedHandle = GCHandle.Alloc(padded, GCHandleType.Pinned);
            try
            {
                var expandedHandle = GCHandle.Alloc(expanded, GCHandleType.Pinned);
                try
                {
                    if (Abi == GrannyAbi.SevenArgument)
                    {
                        decompress7!(
                            format,
                            compressed.Length,
                            compressedHandle.AddrOfPinnedObject(),
                            stop0,
                            stop1,
                            stop2,
                            expandedHandle.AddrOfPinnedObject());
                    }
                    else
                    {
                        decompress8!(
                            format,
                            0,
                            compressed.Length,
                            compressedHandle.AddrOfPinnedObject(),
                            stop0,
                            stop1,
                            stop2,
                            expandedHandle.AddrOfPinnedObject());
                    }
                }
                finally
                {
                    expandedHandle.Free();
                }
            }
            finally
            {
                compressedHandle.Free();
            }

            return expanded;
        }

        public byte[] DecompressBinkTexture(
            int width,
            int height,
            uint subFormat,
            byte[] payload)
        {
            var hasDirectDecoder = binkDecompress is not null && getBinkLayout is not null;
            var hasCopyFallback =
                copyTextureImage is not null && rgb888Layout != 0 && rgba8888Layout != 0;
            if (!hasDirectDecoder && !hasCopyFallback)
            {
                throw new InvalidDataException(
                    "this granny2.dll exposes neither a direct nor high-level Granny Bink " +
                    "texture decoder");
            }

            if (width <= 0 || width > MaxTextureDimension ||
                height <= 0 || height > MaxTextureDimension)
            {
                throw new InvalidDataException(
                    $"texture dimensions must be between 1 and {MaxTextureDimension}");
            }

            if ((subFormat & ~BinkKnownFlags) != 0)
            {
                throw new InvalidDataException(
                    $"unknown Granny Bink subformat bits 0x{subFormat & ~BinkKnownFlags:x}");
            }

            if (!hasDirectDecoder && subFormat != 0)
            {
                throw new InvalidDataException(
                    "the Granny 2.1 CopyTextureImage fallback is restricted to its observed " +
                    "SubFormat=0 RGB888 corpus; it cannot safely decode newer Bink1/alpha flags");
            }

            ArgumentNullException.ThrowIfNull(payload);
            if (payload.Length == 0 || payload.Length > MaxBufferSize - BinkSourcePadding)
            {
                throw new InvalidDataException(
                    $"Bink payload size must be between 1 and " +
                    $"{MaxBufferSize - BinkSourcePadding}");
            }

            var hasAlpha = (subFormat & BinkEncodeAlpha) != 0;
            var nativeBytesPerPixel = hasAlpha ? 4 : 3;
            var pixelCount = checked((long)width * height);
            var nativeSize = checked(pixelCount * nativeBytesPerPixel);
            var rgbaSize = checked(pixelCount * 4);
            if (nativeSize > MaxBufferSize - BinkDestinationGuard || rgbaSize > MaxBufferSize)
            {
                throw new InvalidDataException(
                    $"decoded texture exceeds the {MaxBufferSize}-byte buffer limit");
            }

            var layout = hasDirectDecoder
                ? getBinkLayout!(hasAlpha ? 1 : 0)
                : hasAlpha ? rgba8888Layout : rgb888Layout;
            ValidateBinkLayout(layout, hasAlpha);

            // This old native bit-reader has no public compressed-padding query. Keep the payload
            // length exact in the ABI while giving speculative word reads a zeroed tail. A guarded
            // destination also turns a small unexpected overwrite into a reported oracle failure.
            var paddedPayload = new byte[checked(payload.Length + BinkSourcePadding)];
            payload.CopyTo(paddedPayload, 0);
            var native = new byte[checked((int)nativeSize + BinkDestinationGuard)];
            native.AsSpan((int)nativeSize).Fill(BinkGuardValue);

            var sourceHandle = GCHandle.Alloc(paddedPayload, GCHandleType.Pinned);
            try
            {
                var destinationHandle = GCHandle.Alloc(native, GCHandleType.Pinned);
                try
                {
                    var source = sourceHandle.AddrOfPinnedObject();
                    var destination = destinationHandle.AddrOfPinnedObject();
                    var destinationStride = checked(width * nativeBytesPerPixel);
                    if (hasDirectDecoder)
                    {
                        binkDecompress!(
                            width,
                            height,
                            subFormat,
                            payload.Length,
                            source,
                            layout,
                            destinationStride,
                            destination);
                    }
                    else
                    {
                        CopyBinkTexture(
                            width,
                            height,
                            subFormat,
                            payload.Length,
                            source,
                            layout,
                            destinationStride,
                            destination);
                    }
                }
                finally
                {
                    destinationHandle.Free();
                }
            }
            finally
            {
                sourceHandle.Free();
            }

            if (native.AsSpan((int)nativeSize).ContainsAnyExcept(BinkGuardValue))
            {
                throw new InvalidDataException(
                    "Granny Bink decoder wrote beyond the expected destination image");
            }

            if (hasAlpha)
            {
                return native.AsSpan(0, (int)rgbaSize).ToArray();
            }

            var rgba = new byte[(int)rgbaSize];
            for (int source = 0, destination = 0;
                 source < nativeSize;
                 source += 3, destination += 4)
            {
                rgba[destination] = native[source];
                rgba[destination + 1] = native[source + 1];
                rgba[destination + 2] = native[source + 2];
                rgba[destination + 3] = 0xFF;
            }

            return rgba;
        }

        private void CopyBinkTexture(
            int width,
            int height,
            uint subFormat,
            int payloadSize,
            nint payload,
            nint destinationLayout,
            int destinationStride,
            nint destination)
        {
            // Granny 2.1 does not export the low-level Bink decoder. Its high-level copy API does,
            // however, accept the ordinary 32-bit reflected structs. Build the smallest valid
            // object graph (one Texture, one Image, one MIP) entirely from the already validated
            // command fields. CopyTextureImage borrows all pointers only for this synchronous call;
            // it does not take ownership. The graph is always freed by this method, while the
            // caller keeps the pinned payload/destination alive around it.
            var graph = Marshal.AllocHGlobal(NativeTextureGraphSize);
            try
            {
                Marshal.Copy(new byte[NativeTextureGraphSize], 0, graph, NativeTextureGraphSize);

                var layoutBytes = new byte[36];
                Marshal.Copy(destinationLayout, layoutBytes, 0, layoutBytes.Length);
                Marshal.Copy(layoutBytes, 0, graph + 24, layoutBytes.Length);

                Marshal.WriteInt32(graph, 4, 0); // TextureType: color map.
                Marshal.WriteInt32(graph, 8, width);
                Marshal.WriteInt32(graph, 12, height);
                Marshal.WriteInt32(graph, 16, 3); // GrannyBinkTextureEncoding.
                Marshal.WriteInt32(graph, 20, checked((int)subFormat));
                Marshal.WriteInt32(graph, 60, 1); // ImageCount.
                Marshal.WriteIntPtr(graph, 64, graph + NativeImageOffset);

                var image = graph + NativeImageOffset;
                Marshal.WriteInt32(image, 0, 1); // MIPLevelCount.
                Marshal.WriteIntPtr(image, 4, graph + NativeMipOffset);

                var mip = graph + NativeMipOffset;
                Marshal.WriteInt32(mip, 0, 0); // Compressed mips have no raw source stride.
                Marshal.WriteInt32(mip, 4, payloadSize);
                Marshal.WriteIntPtr(mip, 8, payload);

                if (!copyTextureImage!(
                        graph,
                        0,
                        0,
                        destinationLayout,
                        width,
                        height,
                        destinationStride,
                        destination))
                {
                    throw new InvalidDataException("GrannyCopyTextureImage rejected the Bink mip");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(graph);
            }
        }

        private static void ValidateBinkLayout(nint layout, bool hasAlpha)
        {
            if (layout == 0)
            {
                throw new InvalidDataException("runtime returned a null Granny Bink pixel layout");
            }

            // granny_pixel_layout: BytesPerPixel, ShiftForComponent[4], BitsForComponent[4].
            var expected = hasAlpha
                ? new[] { 4, 0, 8, 16, 24, 8, 8, 8, 8 }
                : new[] { 3, 0, 8, 16, 0, 8, 8, 8, 0 };
            for (var index = 0; index < expected.Length; index++)
            {
                var actual = Marshal.ReadInt32(layout, index * sizeof(int));
                if (actual != expected[index])
                {
                    throw new InvalidDataException(
                        $"runtime returned an unexpected Granny Bink pixel layout at word " +
                        $"{index}: expected {expected[index]}, got {actual}");
                }
            }
        }

        public void Dispose() => NativeLibrary.Free(library);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetPaddingDelegate(int format);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void Decompress7(
            int format,
            int compressedBytesSize,
            nint compressedBytes,
            int stop0,
            int stop1,
            int stop2,
            nint decompressedBytes);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void Decompress8(
            int format,
            int fileIsByteReversed,
            int compressedBytesSize,
            nint compressedBytes,
            int stop0,
            int stop1,
            int stop2,
            nint decompressedBytes);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate nint GetBinkLayoutDelegate(int alpha);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void BinkDecompressDelegate(
            int width,
            int height,
            uint flags,
            int sourceSize,
            nint source,
            nint destinationLayout,
            int destinationStride,
            nint destination);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool CopyTextureImageDelegate(
            nint texture,
            int imageIndex,
            int mipIndex,
            nint destinationLayout,
            int destinationWidth,
            int destinationHeight,
            int destinationStride,
            nint destination);
    }

    private static void ValidateStops(int stop0, int stop1, int stop2)
    {
        if (stop0 < 0 || stop0 > stop1 || stop1 > stop2 || stop2 <= 0)
        {
            throw new InvalidDataException(
                $"invalid stops: require 0 <= stop0 <= stop1 <= stop2, got {stop0}/{stop1}/{stop2}");
        }
    }

    private sealed class UsageException(string message) : Exception(message);
}
