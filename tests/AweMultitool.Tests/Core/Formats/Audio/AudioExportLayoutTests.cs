using AweMultitool.Core.Formats.Audio;

namespace AweMultitool.Tests.Core.Formats.Audio;

public sealed class AudioExportLayoutTests
{
    [Fact]
    public void ContainerNamesReserveLooseAndDisambiguateRepeatedStems()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "loose" };

        Assert.Equal("effects", AudioExportLayout.ContainerName(
            Path.Combine("first", "effects.omt"), taken));
        Assert.Equal("effects-omt", AudioExportLayout.ContainerName(
            Path.Combine("second", "effects.omt"), taken));
        Assert.Equal("effects-omt-2", AudioExportLayout.ContainerName(
            Path.Combine("third", "effects.OMT"), taken));
        Assert.Equal("loose-omt", AudioExportLayout.ContainerName("loose.omt", taken));
    }

    [Fact]
    public void ContainerAndChunkNamesReserveTheirPostSanitisationIdentity()
    {
        var containers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "loose" };
        Assert.Equal("_CON", AudioExportLayout.ContainerName("CON.omt", containers));
        Assert.Equal("_CON-omt", AudioExportLayout.ContainerName("_CON.omt", containers));

        var sounds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("_CON", AudioExportLayout.SoundName("CON", sounds));
        Assert.Equal("_CON-2", AudioExportLayout.SoundName("_CON", sounds));
        Assert.Equal("bad_", AudioExportLayout.SoundName("bad?", sounds));
        Assert.Equal("bad_-2", AudioExportLayout.SoundName("bad*", sounds));
    }

    [Fact]
    public void LooseNamesPreserveTreeAndDisambiguatePortableCollisions()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var first = Loose(@"voices\CON.wav");
        var second = Loose(@"voices\_CON.sbv");
        var invalidA = Loose(@"voices\bad?.wav");
        var invalidB = Loose(@"voices\bad*.sbv");

        Assert.Equal("voices/_CON", AudioExportLayout.LooseName(first, taken));
        Assert.Equal("voices/_CON-sbv", AudioExportLayout.LooseName(second, taken));
        Assert.Equal("voices/bad_", AudioExportLayout.LooseName(invalidA, taken));
        Assert.Equal("voices/bad_-sbv", AudioExportLayout.LooseName(invalidB, taken));
    }

    private static AudioRef Loose(string relativePath)
    {
        return new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = relativePath,
            RelativePath = relativePath,
            Name = Path.GetFileNameWithoutExtension(relativePath)
        };
    }
}