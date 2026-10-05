using System.Buffers.Binary;
using System.Text;
using AweMultitool.CLI;

namespace AweMultitool.Tests.CLI;

/// <summary>Exercises destination reservations through actual container discovery and CLI export.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class AudioCommandContainerPlanTests
{
    /// <summary>Empty containers consume no names; populated containers keep distinct folders and sanitized sound names.</summary>
    /// <param name="listOnly">Whether discovery and metadata reporting must leave the output absent.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContainerDiscoveryPreservesLayoutAndListing(bool listOnly)
    {
        var root = Path.Combine(Path.GetTempPath(), $"awe-audio-plan-{Guid.NewGuid():N}");
        var input = Path.Combine(root, "input");
        var output = Path.Combine(root, "output");
        try
        {
            var first = WaveTestData.Create(0x31);
            var second = WaveTestData.Create(0x52);
            var third = WaveTestData.Create(0x73);
            WriteContainer(input, "sounds.omt", []);
            WriteContainer(input, Path.Combine("a", "sounds.omt"), [("bad?", first), ("bad*", second)]);
            WriteContainer(input, Path.Combine("b", "sounds.omt"), [("bad?", third)]);

            Assert.Equal(0, AudioCommand.Execute(input, output, listOnly, true,
                TestContext.Current.CancellationToken));

            if (listOnly)
            {
                Assert.False(Directory.Exists(output));
                return;
            }

            Assert.Equal(first, File.ReadAllBytes(Path.Combine(output, "sounds", "bad_.wav")));
            Assert.Equal(second, File.ReadAllBytes(Path.Combine(output, "sounds", "bad_-2.wav")));
            Assert.Equal(third, File.ReadAllBytes(Path.Combine(output, "sounds-omt", "bad_.wav")));
            Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    /// <summary>Writes tiny independently encoded revision-two containers with exact RIFF payloads and stored names.</summary>
    /// <param name="root">The isolated input directory.</param>
    /// <param name="relativePath">The discovery pathname, including any child directory.</param>
    /// <param name="sounds">The stored occurrence order and raw sound bytes.</param>
    private static void WriteContainer(string root, string relativePath, (string Name, byte[] Bytes)[] sounds)
    {
        using var stream = new MemoryStream();
        var directoryOffset = 8 + sounds.Sum(sound => sound.Bytes.Length);
        stream.Write("0MF2"u8);
        WriteWord(stream, directoryOffset);
        foreach (var sound in sounds) stream.Write(sound.Bytes);
        WriteWord(stream, 1);
        stream.Write("Wave"u8);
        WriteWord(stream, sounds.Length);
        var offset = 8;
        for (var index = 0; index < sounds.Length; index++)
        {
            var sound = sounds[index];
            WriteWord(stream, index + 1);
            WriteWord(stream, offset);
            WriteWord(stream, sound.Bytes.Length);
            var name = Encoding.ASCII.GetBytes(sound.Name);
            stream.WriteByte(checked((byte)name.Length));
            stream.Write(name);
            offset += sound.Bytes.Length;
        }
        WriteWord(stream, 0);
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, stream.ToArray());
    }

    /// <summary>Encodes one directory value independently of the production OMT parser.</summary>
    /// <param name="stream">The fixture destination.</param>
    /// <param name="value">The nonnegative directory count, identity or extent.</param>
    private static void WriteWord(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
