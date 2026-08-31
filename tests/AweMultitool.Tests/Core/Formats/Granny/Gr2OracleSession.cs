using System.Buffers.Binary;
using System.Diagnostics;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>A persistent x86 subprocess connection to the developer-only shipped-runtime oracle.</summary>
internal sealed class Gr2OracleSession : IDisposable
{
    private readonly Process _process;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly Task<string> _standardError;

    public Gr2OracleSession(string x86Dotnet, string oracle, string runtime)
    {
        var start = new ProcessStartInfo(x86Dotnet)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(oracle);
        start.ArgumentList.Add("--dll");
        start.ArgumentList.Add(runtime);
        start.ArgumentList.Add("--framed");
        _process = Process.Start(start) ??
            throw new InvalidOperationException("Could not start Granny2Oracle.");
        _input = _process.StandardInput.BaseStream;
        _output = _process.StandardOutput.BaseStream;
        _standardError = _process.StandardError.ReadToEndAsync();
    }

    public byte[] Decode(Gr2Section section)
    {
        Span<byte> request = stackalloc byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)section.Compression);
        BinaryPrimitives.WriteUInt32LittleEndian(request[4..], checked((uint)section.DataSize));
        BinaryPrimitives.WriteUInt32LittleEndian(request[8..], checked((uint)section.First16Bit));
        BinaryPrimitives.WriteUInt32LittleEndian(request[12..], checked((uint)section.First8Bit));
        BinaryPrimitives.WriteUInt32LittleEndian(
            request[16..], checked((uint)section.ExpandedDataSize));
        _input.Write(request);
        _input.Write(section.Data.Span);
        _input.Flush();

        Span<byte> response = stackalloc byte[8];
        _output.ReadExactly(response);
        var status = BinaryPrimitives.ReadUInt32LittleEndian(response);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(response[4..]);
        if (status != 0 || size != section.ExpandedDataSize)
        {
            throw new InvalidDataException(
                $"Granny2Oracle returned status {status} and size {size} for " +
                $"section {section.Index} ({section.ExpandedDataSize} expected).");
        }

        var expanded = new byte[size];
        _output.ReadExactly(expanded);
        return expanded;
    }

    public void Dispose()
    {
        _input.Dispose();
        if (!_process.WaitForExit(5_000))
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
        }

        _output.Dispose();
        _ = _standardError.GetAwaiter().GetResult();
        _process.Dispose();
    }
}
