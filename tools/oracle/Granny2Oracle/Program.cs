using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Granny2Oracle — a developer-only differential oracle for the proprietary compression embedded
// in the game's granny2.dll. It calls the shipped runtime and does not reimplement either codec.
// Run this AnyCPU assembly with the x86 dotnet host because all known game DLLs are PE32 x86.

internal static class Program
{
    private const int MaxBufferSize = 512 * 1024 * 1024;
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
        writer.WriteLine();
        writer.WriteLine("GRANNY2_DLL may supply the DLL path. Run with the x86 dotnet host.");
    }

    private sealed record Options(
        string? DllPath,
        bool Padding,
        bool Framed,
        int? Format,
        string? FilePath,
        int? Section,
        string? OutputPath,
        bool Help)
    {
        public static Options Parse(string[] args)
        {
            string? dll = Environment.GetEnvironmentVariable("GRANNY2_DLL");
            string? file = null;
            string? output = null;
            int? section = null;
            int? format = null;
            var padding = false;
            var framed = false;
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
                    case "--format":
                        format = ParseNonNegativeInt(ReadValue(args, ref i, "--format"), "format");
                        break;
                    case "--file":
                        file = ReadValue(args, ref i, "--file");
                        break;
                    case "--section":
                        section = ParseNonNegativeInt(ReadValue(args, ref i, "--section"), "section");
                        break;
                    case "--output":
                    case "--out":
                        output = ReadValue(args, ref i, args[i]);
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

            var modeCount = (padding ? 1 : 0) + (framed ? 1 : 0) + (file is not null ? 1 : 0);
            if (!help && modeCount != 1)
            {
                throw new UsageException("choose exactly one of --padding, --framed, or --file.");
            }

            if (!padding && format is not null)
            {
                throw new UsageException(
                    "--format is only valid with --padding; frames and files carry their format.");
            }

            if (framed && (section is not null || output is not null))
            {
                throw new UsageException("--section and --output are only valid in --file mode.");
            }

            return new Options(dll, padding, framed, format, file, section, output, help);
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

        private readonly nint library;
        private readonly Decompress7? decompress7;
        private readonly Decompress8? decompress8;
        private readonly GetPaddingDelegate getPadding;

        private GrannyRuntime(
            nint library,
            GrannyAbi abi,
            Decompress7? decompress7,
            Decompress8? decompress8,
            GetPaddingDelegate getPadding)
        {
            this.library = library;
            Abi = abi;
            this.decompress7 = decompress7;
            this.decompress8 = decompress8;
            this.getPadding = getPadding;
        }

        public GrannyAbi Abi { get; }

        public string AbiLabel => Abi == GrannyAbi.SevenArgument
            ? "2.1-style/7-argument"
            : "2.4-style/8-argument";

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
                if (has7)
                {
                    var decompress = Marshal.GetDelegateForFunctionPointer<Decompress7>(address7);
                    return new GrannyRuntime(
                        handle, GrannyAbi.SevenArgument, decompress, null, padding);
                }

                var decompress8 = Marshal.GetDelegateForFunctionPointer<Decompress8>(address8);
                return new GrannyRuntime(
                    handle, GrannyAbi.EightArgument, null, decompress8, padding);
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
