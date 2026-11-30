using System.Buffers.Binary;
using AweMultitool.CLI;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Verifies legacy archive command outputs through its registered streaming operation.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class ArchiveCommandExtractionTests
{
    /// <summary>Stored and compressed cabinet records retain ordered last-name-wins replacement and verbose counts.</summary>
    /// <param name="compressed">Whether the second record uses an independent DEFLATE block.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CabinetRetainsOverwriteAndDuplicateNameBehavior(bool compressed)
    {
        using var fixture = new CabinetFixture(("same.bin", [1, 2, 3], false), ("same.bin", [7, 8], compressed));
        var output = Path.Combine(fixture.Root, "output");
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "same.bin"), [99]);

        var result = Capture(() => ArchiveCommand.Execute(fixture.Header, output, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("InstallShield 5 cabinet: 2 file(s) in 1 directory(ies)", result.Output);
        Assert.Contains("Extracted 2 file(s)", result.Output);
        Assert.Contains("same.bin 3 bytes", result.Output);
        Assert.Contains("same.bin 2 bytes", result.Output);
        Assert.True(result.Output.IndexOf("same.bin 3 bytes", StringComparison.Ordinal) <
            result.Output.IndexOf("same.bin 2 bytes", StringComparison.Ordinal));
        Assert.Equal(new byte[] { 7, 8 }, File.ReadAllBytes(Path.Combine(output, "same.bin")));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>OMT revision-specific identities, duplicate suffixes, wave extension, empty payload and source stem remain intact.</summary>
    /// <param name="version">The original directory revision.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void OmtRetainsNamesContentsOrderingAndReplacement(int version)
    {
        using var directory = new ModelExportTestDirectory();
        var source = ArchiveExtractionFixture.Write(directory.Root, version);
        var output = Path.Combine(directory.Root, "output");
        var extracted = Path.Combine(output, "fixture");
        var firstName = version == 1 ? "Canv_9" : "face_9";
        var secondName = version == 1 ? "Canv_7" : "face_7";
        var emptyName = version == 1 ? "Canv_8" : "empty";
        var waveName = version == 1 ? "Wave_4.wav" : "voice.wav";
        Directory.CreateDirectory(Path.Combine(extracted, "Canv"));
        File.WriteAllBytes(Path.Combine(extracted, "Canv", firstName), [99, 99]);

        var result = Capture(() => ArchiveCommand.Execute(source, output, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("OMT container: 4 chunk(s) across 2 type(s)", result.Output);
        Assert.Contains("Extracted 4 file(s)", result.Output);
        Assert.Contains($"Canv/{firstName} 1 bytes", result.Output);
        Assert.Contains($"Wave/{waveName} 2 bytes", result.Output);
        Assert.True(result.Output.IndexOf(firstName, StringComparison.Ordinal) <
            result.Output.IndexOf(secondName, StringComparison.Ordinal));
        Assert.Equal(new byte[] { 11 }, File.ReadAllBytes(Path.Combine(extracted, "Canv", firstName)));
        Assert.Equal(new byte[] { 22 }, File.ReadAllBytes(Path.Combine(extracted, "Canv", secondName)));
        Assert.Empty(File.ReadAllBytes(Path.Combine(extracted, "Canv", emptyName)));
        Assert.Equal(new byte[] { 33, 44 }, File.ReadAllBytes(Path.Combine(extracted, "Wave", waveName)));
        Assert.Equal(4, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Malformed later records keep the existing failure code, prior completed output and unchanged old destination.</summary>
    [Fact]
    public void FailureRetainsCompletedOutputsWithoutPublishingPartialReplacement()
    {
        using var fixture = new Is7CabinetExportFixture(
            ("first.bin", [11], 1), ("bad.bin", [22], 999), ("later.bin", [33], 1));
        var output = Path.Combine(fixture.Root, "output");
        Directory.CreateDirectory(output);
        var badPath = Path.Combine(output, "bad.bin");
        File.WriteAllBytes(badPath, [99]);

        var result = Capture(() => ArchiveCommand.Execute(fixture.Header, output, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Error:", result.Output);
        Assert.DoesNotContain("Extracted ", result.Output);
        Assert.Equal(new byte[] { 11 }, File.ReadAllBytes(Path.Combine(output, "first.bin")));
        Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(badPath));
        Assert.False(File.Exists(Path.Combine(output, "later.bin")));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Decoded excess discovered after streaming begins never replaces an existing destination or leaves a temporary.</summary>
    [Fact]
    public void CompressedOverrunPreservesExistingDestination()
    {
        using var fixture = new CabinetFixture(("bad.bin", new byte[128 * 1024], true));
        var header = File.ReadAllBytes(fixture.Header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x80 + 4 + 0x0A), 64 * 1024);
        File.WriteAllBytes(fixture.Header, header);
        var output = Path.Combine(fixture.Root, "output");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, "bad.bin");
        File.WriteAllBytes(destination, [99]);

        var result = Capture(() => ArchiveCommand.Execute(fixture.Header, output, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("exceeds", result.Output, StringComparison.Ordinal);
        Assert.Equal(new byte[] { 99 }, File.ReadAllBytes(destination));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>A large unused OMT payload gap never becomes a whole-container managed allocation.</summary>
    [Fact]
    public void OmtExtractionDoesNotAllocateUnusedContainerPayload()
    {
        using var directory = new ModelExportTestDirectory();
        const int gap = 16 * 1024 * 1024;
        var source = ArchiveExtractionFixture.Write(directory.Root, 3, gap);
        var output = Path.Combine(directory.Root, "output");
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(0, Capture(() => ArchiveCommand.Execute(source, output, false, token)).ExitCode);
        var before = GC.GetTotalAllocatedBytes(precise: true);

        var result = Capture(() => ArchiveCommand.Execute(source, output, false, token));
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("Canv/", result.Output);
        Assert.True(allocated < gap / 2,
            $"Extracting four tiny records allocated {allocated} bytes for a {gap}-byte unused payload gap.");
    }

    /// <summary>Missing and unrecognized inputs retain exit one; cancellation occurs before any output is created.</summary>
    [Fact]
    public void InvalidInputAndCancellationRetainTheirContracts()
    {
        using var fixture = new CabinetFixture(("one.bin", [1], false));
        var output = Path.Combine(fixture.Root, "output");
        var missing = Path.Combine(fixture.Root, "missing.omt");
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(1, Capture(() => ArchiveCommand.Execute(missing, output, false, token)).ExitCode);
        var unknown = Path.Combine(fixture.Root, "unknown.bin");
        File.WriteAllBytes(unknown, "not an archive"u8.ToArray());
        Assert.Equal(1, Capture(() => ArchiveCommand.Execute(unknown, output, false, token)).ExitCode);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ArchiveCommand.Execute(fixture.Header, output, false, canceled.Token));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>The registered operation observes cancellation after the committed item without deleting it or starting another.</summary>
    [Fact]
    public async Task RegisteredOperationRetainsFirstCommitWhenObserverCancels()
    {
        using var fixture = new CabinetFixture(("first.bin", [11], true), ("later.bin", [22], true));
        var output = Path.Combine(fixture.Root, "output");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var written = new List<string>();
        var request = new ArchiveExtractionRequest(fixture.Header, output, itemWritten: (entry, length) =>
        {
            Assert.Equal(1, length);
            written.Add(entry.FullName);
            cancellation.Cancel();
        });

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.ExtractArchiveAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal("first.bin", Assert.Single(written));
        Assert.Equal(new byte[] { 11 }, await File.ReadAllBytesAsync(Path.Combine(output, "first.bin"),
            TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        using var released = File.Open(fixture.Volume, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(released.Length > 0);
    }

    /// <summary>Captures plain console output and always restores the process console after command failure.</summary>
    /// <param name="execute">The command using the current test's cancellation token.</param>
    /// <returns>The compatibility exit code and rendered output.</returns>
    private static (int ExitCode, string Output) Capture(Func<int> execute)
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
