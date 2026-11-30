using System.Buffers.Binary;
using System.Text;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks metadata-only OMT command reads against observable directory output and allocation bounds.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class OmtCommandStreamTests
{
    /// <summary>Each supported revision retains version, census, original entry order and duplicate-name identities.</summary>
    /// <param name="version">The authored OMT directory revision.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ListingPreservesVersionAndDirectoryOccurrences(int version)
    {
        using var directory = new ModelExportTestDirectory();
        var path = WriteContainer(directory.Root, version, 128);

        var result = CaptureOutput(() => OmtCommand.Execute(path, true, TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"fixture.omt v{version}", result.Output);
        Assert.Contains("3DSh=2, Canv=1", result.Output);
        var firstName = version == 1 ? "3DSh_9" : "prop_9";
        var secondName = version == 1 ? "3DSh_7" : "PROP_7";
        var canvasName = version == 1 ? "Canv_4" : "image";
        var first = $"[9] 3DSh/{firstName} @16 1 bytes";
        var second = $"[7] 3DSh/{secondName} @17 1 bytes";
        Assert.Contains(first, result.Output);
        Assert.Contains(second, result.Output);
        Assert.Contains($"[4] Canv/{canvasName} @18 1 bytes", result.Output);
        Assert.True(result.Output.IndexOf(first, StringComparison.Ordinal) <
            result.Output.IndexOf(second, StringComparison.Ordinal));
    }

    /// <summary>A large unneeded payload gap does not become a whole-file managed allocation during inspection.</summary>
    [Fact]
    public void CensusDoesNotAllocateContainerPayload()
    {
        using var directory = new ModelExportTestDirectory();
        const int payloadGap = 4 * 1024 * 1024;
        var path = WriteContainer(directory.Root, 3, payloadGap);
        var token = TestContext.Current.CancellationToken;
        _ = CaptureOutput(() => OmtCommand.Execute(path, false, token));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = CaptureOutput(() => OmtCommand.Execute(path, false, token));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("3DSh=2, Canv=1", result.Output);
        Assert.DoesNotContain("[9]", result.Output);
        Assert.True(allocated < payloadGap,
            $"Directory census allocated {allocated} bytes for a {payloadGap}-byte unused payload gap.");
    }

    /// <summary>A truncated source keeps its original failure result, and cancellation still precedes source lookup.</summary>
    [Fact]
    public void MalformedInputAndPreCancellationRetainTheirContracts()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "broken.omt");
        File.WriteAllBytes(path, new byte[7]);

        var result = CaptureOutput(() => OmtCommand.Execute(path, true, TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("OMT file is 7 bytes, too short to hold a header.", result.Output);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => OmtCommand.Execute(
            Path.Combine(directory.Root, "absent.omt"), false, canceled.Token));
    }

    /// <summary>Writes a tiny directory after an arbitrary payload gap without creating a payload-sized array.</summary>
    /// <param name="root">The validated test-owned output directory.</param>
    /// <param name="version">The directory revision to encode.</param>
    /// <param name="directoryOffset">The absolute directory start after unused chunk storage.</param>
    /// <returns>The complete synthetic container path.</returns>
    private static string WriteContainer(string root, int version, int directoryOffset)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "fixture.omt");
        using var source = File.Create(path);
        source.Write(Encoding.ASCII.GetBytes(version switch { 1 => "0MFS", 2 => "0MF2", _ => "0MF3" }));
        WriteWord(source, directoryOffset);
        source.SetLength(directoryOffset);
        source.Position = directoryOffset;
        WriteWord(source, 2);
        source.Write("3DSh"u8);
        WriteWord(source, 2);
        WriteEntry(source, version, 9, 16, "prop");
        WriteEntry(source, version, 7, 17, "PROP");
        source.Write("Canv"u8);
        WriteWord(source, 1);
        WriteEntry(source, version, 4, 18, "image");
        WriteWord(source, 0);
        return path;
    }

    /// <summary>Encodes one independent chunk occurrence with a short name and the revision's compression flag.</summary>
    /// <param name="source">The open fixture destination.</param>
    /// <param name="version">The directory revision.</param>
    /// <param name="id">The original chunk identity.</param>
    /// <param name="offset">The original single-byte payload location.</param>
    /// <param name="name">The authored ASCII name, omitted by revision one.</param>
    private static void WriteEntry(Stream source, int version, int id, int offset, string name)
    {
        WriteWord(source, id);
        WriteWord(source, offset);
        WriteWord(source, 1);
        if (version >= 2)
        {
            var bytes = Encoding.ASCII.GetBytes(name);
            source.WriteByte((byte)bytes.Length);
            source.Write(bytes);
        }
        if (version >= 3) source.WriteByte(0);
    }

    /// <summary>Writes an original big-endian directory word without using the production reader.</summary>
    /// <param name="source">The open fixture destination.</param>
    /// <param name="value">The integer to encode.</param>
    private static void WriteWord(Stream source, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        source.Write(bytes);
    }

    /// <summary>Captures actual command text while restoring the process console even after an exception.</summary>
    /// <param name="execute">The command to invoke.</param>
    /// <returns>The exit code and rendered plain text.</returns>
    private static (int ExitCode, string Output) CaptureOutput(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }
}
