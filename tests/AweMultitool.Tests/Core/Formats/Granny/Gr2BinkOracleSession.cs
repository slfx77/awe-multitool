using System.Buffers.Binary;
using System.Diagnostics;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Persistent x86 connection to Granny2Oracle's developer-only Bink texture mode.</summary>
internal sealed class Gr2BinkOracleSession : IDisposable
{
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);

    private readonly Process process;
    private readonly Stream input;
    private readonly Stream output;
    private readonly Task<string> standardError;

    public Gr2BinkOracleSession(string x86Dotnet, string oracle, string runtime)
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
        start.ArgumentList.Add("--bink-framed");
        process = Process.Start(start) ??
            throw new InvalidOperationException("Could not start Granny2Oracle Bink mode.");
        input = process.StandardInput.BaseStream;
        output = process.StandardOutput.BaseStream;
        standardError = process.StandardError.ReadToEndAsync();
    }

    public byte[] Decode(int width, int height, int subFormat, ReadOnlySpan<byte> payload)
    {
        Span<byte> request = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(request, checked((uint)width));
        BinaryPrimitives.WriteUInt32LittleEndian(request[4..], checked((uint)height));
        BinaryPrimitives.WriteUInt32LittleEndian(request[8..], checked((uint)subFormat));
        BinaryPrimitives.WriteUInt32LittleEndian(request[12..], checked((uint)payload.Length));
        input.Write(request);
        input.Write(payload);
        input.Flush();

        var response = new byte[8];
        ReadExactlyWithTimeout(response);
        var status = BinaryPrimitives.ReadUInt32LittleEndian(response);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(4));
        var expectedSize = checked(width * height * 4);
        if (status != 0 || size != expectedSize)
        {
            throw new InvalidDataException(
                $"Granny2Oracle Bink mode returned status {status} and size {size} " +
                $"({expectedSize} expected).");
        }

        var rgba = new byte[size];
        ReadExactlyWithTimeout(rgba);
        return rgba;
    }

    private void ReadExactlyWithTimeout(Memory<byte> destination)
    {
        using var timeout = new CancellationTokenSource(ResponseTimeout);
        try
        {
            output.ReadExactlyAsync(destination, timeout.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException error)
        {
            throw new TimeoutException(
                $"Granny2Oracle did not answer within {ResponseTimeout.TotalSeconds} seconds.",
                error);
        }
    }

    public void Dispose()
    {
        input.Dispose();
        if (!process.WaitForExit(5_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        output.Dispose();
        _ = standardError.GetAwaiter().GetResult();
        process.Dispose();
    }
}
