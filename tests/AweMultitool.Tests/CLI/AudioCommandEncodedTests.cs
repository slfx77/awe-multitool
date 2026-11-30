using System.Buffers.Binary;
using System.CommandLine;
using AweMultitool.CLI;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks explicit original-byte candidate export without changing the default WAVE command.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class AudioCommandEncodedTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("awe-audio-encoded-cli-").FullName;

    /// <summary>The real parser admits a candidate only when requested and never labels its metadata as decoded.</summary>
    /// <param name="listOnly">Whether the actual action lists instead of publishing original bytes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitOptionRetainsUnknownMetadataAndOriginalSuffix(bool listOnly)
    {
        var bytes = "not an MP3; deliberately unprobed"u8.ToArray();
        var input = Write("music.MP3", bytes);
        var output = Path.Combine(_root, "output");
        var rejected = Capture(() => AudioCommand.Execute(input, output, listOnly, true,
            TestContext.Current.CancellationToken));
        Assert.Equal(1, rejected.ExitCode);
        Assert.False(Directory.Exists(output));

        var arguments = new List<string> { input, "--include-encoded", "--metadata", "-o", output };
        if (listOnly) arguments.Add("--list");
        var result = Capture(() =>
        {
            var parsed = AudioCommand.Create().Parse(arguments.ToArray());
            Assert.Empty(parsed.Errors);
            return parsed.Invoke();
        });

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("music.MP3", result.Output, StringComparison.Ordinal);
        Assert.Contains("codec, duration and loops unknown", result.Output, StringComparison.Ordinal);
        Assert.Contains("0 sound(s)", result.Output, StringComparison.Ordinal);
        Assert.Contains("+ 1 unprobed encoded candidate(s)", result.Output, StringComparison.Ordinal);
        if (listOnly) Assert.False(Directory.Exists(output));
        else
        {
            var destination = Assert.Single(Directory.GetFiles(output));
            Assert.Equal("music.MP3", Path.GetFileName(destination));
            Assert.Equal(bytes, File.ReadAllBytes(destination));
            Assert.False(Directory.Exists(Path.Combine(output, "loose")));
        }
        using var released = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(released.CanWrite);
    }

    /// <summary>Mixed discovery preserves WAVE reporting and tree layout while counting unknown candidates separately.</summary>
    /// <param name="includeEncoded">Whether to opt into the same candidate policy as the native pane.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectoryDiscoveryPreservesDefaultAndMixedOrdering(bool includeEncoded)
    {
        var first = "first unprobed payload"u8.ToArray();
        var second = new byte[] { 3, 1, 4 };
        var wave = WaveTestData.Create(0x42);
        Write("input/a-track.mp3", first);
        Write("input/b-voice.sbv", wave);
        Write("input/nested/c-track.FLAC", second);
        Write("input/unrelated.bin", first);
        Write("input/broken.wav", first);
        var input = Path.Combine(_root, "input");
        var output = Path.Combine(_root, "output");

        var result = Capture(() => AudioCommand.Execute(input, output, false, true, includeEncoded,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Extracted 1 sound(s)", result.Output, StringComparison.Ordinal);
        Assert.Equal(wave, File.ReadAllBytes(Path.Combine(output, "loose", "b-voice.wav")));
        var files = Directory.GetFiles(output, "*", SearchOption.AllDirectories);
        Assert.Equal(includeEncoded ? 3 : 1, files.Length);
        if (includeEncoded)
        {
            Assert.Equal(first, File.ReadAllBytes(Path.Combine(output, "loose", "a-track.mp3")));
            Assert.Equal(second, File.ReadAllBytes(Path.Combine(output, "loose", "nested", "c-track.FLAC")));
            Assert.Contains("+ 2 unprobed encoded candidate(s)", result.Output, StringComparison.Ordinal);
            var firstIndex = result.Output.IndexOf("a-track.mp3", StringComparison.Ordinal);
            var waveIndex = result.Output.IndexOf("b-voice.sbv", StringComparison.Ordinal);
            var lastIndex = result.Output.IndexOf("c-track.FLAC", StringComparison.Ordinal);
            Assert.True(firstIndex >= 0 && firstIndex < waveIndex && waveIndex < lastIndex);
        }
        else Assert.DoesNotContain("unprobed", result.Output, StringComparison.Ordinal);
    }

    /// <summary>A recognized RIFF header keeps the original WAVE parser and output convention despite an encoded suffix.</summary>
    /// <param name="valid">Whether the recognized WAVE is complete or fails its existing metadata parser.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WaveMagicRetainsValidationPrecedence(bool valid)
    {
        var bytes = WaveTestData.Create(0x63);
        if (!valid)
        {
            bytes = bytes[..12];
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 4);
        }
        var input = Write("disguised.mp3", bytes);
        var output = Path.Combine(_root, "output");

        var result = Capture(() => AudioCommand.Execute(input, output, false, true, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(valid ? 0 : 1, result.ExitCode);
        Assert.DoesNotContain("unprobed", result.Output, StringComparison.Ordinal);
        if (valid)
        {
            var destination = Assert.Single(Directory.GetFiles(output));
            Assert.Equal("disguised.wav", Path.GetFileName(destination));
            Assert.Equal(bytes, File.ReadAllBytes(destination));
        }
        else Assert.False(Directory.Exists(output));
    }

    /// <summary>The explicit option does not admit unrelated suffixes or bypass the existing WAVE filename policy.</summary>
    /// <param name="extension">The ineligible direct-input suffix.</param>
    [Theory]
    [InlineData(".bin")]
    [InlineData(".wav")]
    public void UnsupportedCandidateRemainsRejected(string extension)
    {
        var input = Write("unknown" + extension, "not audio"u8.ToArray());
        var output = Path.Combine(_root, "output");

        var result = Capture(() => AudioCommand.Execute(input, output, false, false, true,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.False(Directory.Exists(output));
        Assert.DoesNotContain("unprobed", result.Output, StringComparison.Ordinal);
    }

    /// <summary>Pre-cancellation leaves a prior original-byte export intact without creating staging output.</summary>
    [Fact]
    public void CancellationPreservesExistingDestination()
    {
        var input = Write("music.mp3", "candidate payload"u8.ToArray());
        var prior = "existing output"u8.ToArray();
        var destination = Write("output/music.mp3", prior);
        var output = Path.GetDirectoryName(destination)!;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var error = Assert.ThrowsAny<OperationCanceledException>(() =>
            AudioCommand.Execute(input, output, false, false, true, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(prior, File.ReadAllBytes(destination));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output)));
    }

    /// <summary>Failed staged publication reports the original platform error, removes staging and releases its retained input.</summary>
    [Fact]
    public void PublicationFailureRetiresStagingAndSource()
    {
        var input = Write("music.mp3", "candidate payload"u8.ToArray());
        var output = Path.Combine(_root, "output");
        var destination = Directory.CreateDirectory(Path.Combine(output, "music.mp3")).FullName;

        var error = Record.Exception(() =>
        {
            _ = Capture(() => AudioCommand.Execute(input, output, false, false, true,
                TestContext.Current.CancellationToken));
        });

        Assert.True(error is IOException or UnauthorizedAccessException,
            $"Expected an I/O or access-denial publication failure, observed {error?.GetType().FullName ?? "no exception"}.");
        Assert.True(Directory.Exists(destination));
        Assert.Empty(Directory.GetFiles(output));
        using var released = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(released.CanWrite);
    }

    /// <summary>Removes only this test's uniquely created synthetic source and output tree.</summary>
    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Authors a small synthetic payload without touching a private corpus.</summary>
    /// <param name="relativePath">The fixture-relative input or existing destination.</param>
    /// <param name="bytes">Exact authored bytes.</param>
    /// <returns>The absolute fixture path.</returns>
    private string Write(string relativePath, byte[] bytes)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Captures plain output while restoring the serialized process-console owner on every exit.</summary>
    /// <param name="execute">The actual synchronous CLI action.</param>
    /// <returns>The original status and emitted text.</returns>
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
        AnsiConsole.Console.Profile.Width = 512;
        try { return (execute(), writer.ToString()); }
        finally { AnsiConsole.Console = previous; }
    }
}
