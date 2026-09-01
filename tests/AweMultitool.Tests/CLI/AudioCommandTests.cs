using AweMultitool.CLI;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.CLI;

[Collection(GrannyCommandConsoleScope.Name)]
public sealed class AudioCommandTests
{
    [Fact]
    public void DirectoryInputExtractsMagicSniffedAudioUnderItsRelativeTreeWithoutCollisions()
    {
        var root = TempDirectory();
        var input = Path.Combine(root, "input");
        var output = Path.Combine(root, "output");
        try
        {
            var first = WaveTestData.Create(0x11);
            var second = WaveTestData.Create(0x22);
            var duplicateA = WaveTestData.Create(0x33);
            var duplicateB = WaveTestData.Create(0x44);

            Write(input, Path.Combine("voices", "scene-a", "line.SBV"), first);
            Write(input, Path.Combine("voices", "scene-b", "line.WAV"), second);
            Write(input, Path.Combine("voices", "scene-a", "shared.sbv"), duplicateA);
            Write(input, Path.Combine("voices", "scene-a", "shared.wav"), duplicateB);
            Write(input, Path.Combine("voices", "bad.wav"), "not RIFF"u8.ToArray());
            Write(input, Path.Combine("voices", "hidden.bin"), WaveTestData.Create(0x55));

            Assert.Equal(0, AudioCommand.Execute(
                input, output, list: false, metadata: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(first, File.ReadAllBytes(Path.Combine(
                output, "loose", "voices", "scene-a", "line.wav")));
            Assert.Equal(second, File.ReadAllBytes(Path.Combine(
                output, "loose", "voices", "scene-b", "line.wav")));

            Assert.Equal(duplicateA, File.ReadAllBytes(Path.Combine(
                output, "loose", "voices", "scene-a", "shared.wav")));
            Assert.Equal(duplicateB, File.ReadAllBytes(Path.Combine(
                output, "loose", "voices", "scene-a", "shared-wav.wav")));
            Assert.Equal(4, Directory.GetFiles(output, "*.wav", SearchOption.AllDirectories).Length);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DirectFileKeepsFlatOutputAndSniffsRegardlessOfExtension()
    {
        var root = TempDirectory();
        var output = Path.Combine(root, "output");
        try
        {
            var bytes = WaveTestData.Create(0x66);
            var input = Write(root, "tone.sound", bytes);

            Assert.Equal(0, AudioCommand.Execute(
                input, output, list: false, metadata: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(output, "tone.wav")));
            Assert.False(Directory.Exists(Path.Combine(output, "loose")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DirectUnrecognizedFileReturnsFailureWithoutCreatingOutput()
    {
        var root = TempDirectory();
        var output = Path.Combine(root, "output");
        try
        {
            var input = Write(root, "not-a-sound.bin", "not RIFF or OMT"u8.ToArray());

            Assert.Equal(1, AudioCommand.Execute(
                input, output, list: false, metadata: false,
                cancellationToken: TestContext.Current.CancellationToken));

            Assert.False(Directory.Exists(output));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string Write(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"awe-audio-command-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
