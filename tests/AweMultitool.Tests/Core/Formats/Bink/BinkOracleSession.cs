using System.Buffers.Binary;
using System.Diagnostics;

namespace AweMultitool.Tests.Core.Formats.Bink;

/// <summary>
/// Persistent x86 connection to the developer-only Bink oracle. The game DLL remains in a child
/// process; tests exchange complete <c>BIKi</c> files and raw RGBA through a bounded binary protocol.
/// </summary>
internal sealed class BinkOracleSession : IDisposable
{
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);

    private readonly Process process;
    private readonly Stream input;
    private readonly Stream output;
    private readonly Task<string> standardError;

    public BinkOracleSession(string x86Dotnet, string oracle, string runtime)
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
        start.ArgumentList.Add("--framed");
        start.ArgumentList.Add("--dll");
        start.ArgumentList.Add(runtime);

        process = Process.Start(start) ??
            throw new InvalidOperationException("Could not start the developer-only Bink oracle.");
        input = process.StandardInput.BaseStream;
        output = process.StandardOutput.BaseStream;
        standardError = process.StandardError.ReadToEndAsync();
    }

    public OracleBinkImage Decode(ReadOnlySpan<byte> bink)
    {
        Span<byte> request = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(request, checked((uint)bink.Length));
        input.Write(request);
        input.Write(bink);
        input.Flush();

        var response = new byte[16];
        ReadExactlyWithTimeout(response);
        var status = BinaryPrimitives.ReadUInt32LittleEndian(response);
        var width = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(4)));
        var height = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(8)));
        var size = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(response.AsSpan(12)));
        if (status != 0 || width is <= 0 or > 8192 || height is <= 0 or > 8192 ||
            size != checked(width * height * 4))
        {
            throw new InvalidDataException(
                $"Bink oracle returned status {status}, dimensions {width}x{height}, and " +
                $"{size} bytes.");
        }

        var rgba = new byte[size];
        ReadExactlyWithTimeout(rgba);
        return new OracleBinkImage(width, height, rgba);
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
                $"Bink oracle did not answer within {ResponseTimeout.TotalSeconds} seconds.", error);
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

internal sealed record OracleBinkImage(int Width, int Height, byte[] Rgba);
