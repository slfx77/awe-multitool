using AweMultitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Preserves thumbnail scheduling boundaries while browser filters share the same filename hints.</summary>
public sealed class ArchiveImageThumbnailAdmissionTests
{
    private static readonly byte[] Payload = [1];
    private static readonly string[] AdmittedExtensions =
        [".bmp", ".png", ".apng", ".jpg", ".jpeg", ".gif", ".tif", ".tiff", ".tga", ".dds",
            ".webp", ".pbm", ".pgm", ".ppm", ".qoi", ".sbg", ".sba"];
    private static readonly string[] OtherExtensions = [".svg", ".ico", ".heic", ".exr", ".ktx", ".bin", ".wav"];

    /// <summary>The original suffix policy stays unchanged and metadata scheduling never opens missing payloads.</summary>
    /// <returns>Completion after every prior suffix and representative unsupported alternatives are classified.</returns>
    [Fact]
    public async Task SharedFilenameHintsPreserveThumbnailScheduling()
    {
        var records = AdmittedExtensions.Concat(OtherExtensions)
            .Select(static extension => ("image" + extension.ToUpperInvariant(), Payload, false)).ToArray();
        using var fixture = new CabinetFixture(records);
        File.Delete(fixture.Volume);
        await using var source = new InstallShieldAssetSource(fixture.Header);

        Assert.All(source.Catalog.Take(AdmittedExtensions.Length),
            entry => Assert.True(ArchiveImageThumbnailProducer.CanRequestThumbnail(entry), entry.OriginalPath));
        Assert.All(source.Catalog.Skip(AdmittedExtensions.Length),
            entry => Assert.False(ArchiveImageThumbnailProducer.CanRequestThumbnail(entry), entry.OriginalPath));
        Assert.Equal("Texture", ArchiveAssetTypeHints.GetKindId("image.dds"));
    }

    /// <summary>OMT display kinds retain declared-type precedence while scheduling preserves its separate legacy hints.</summary>
    /// <returns>Completion after genuine OMT catalog records exercise nameless canvas and misleading image suffixes.</returns>
    [Fact]
    public async Task DeclaredOmtKindsDoNotReplaceThumbnailFilenameHints()
    {
        using var fixture = new OmtAssetSourceFixture(("Canv", 1, "", [1]),
            ("Wave", 2, "animation.apng", [2]), ("3DSh", 3, "animation.apng", [3]),
            ("DATA", 4, "animation.apng", [4]), ("DATA", 5, "unknown", [5]), ("Canv", 6, "empty", []));
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);

        Assert.Equal(["Image", "Audio", "Model", "Other", "Other", "Image"],
            source.Catalog.Select(ArchiveAssetTypeHints.GetKindId));
        Assert.Equal([true, true, true, true, false, false],
            source.Catalog.Select(ArchiveImageThumbnailProducer.CanRequestThumbnail));
    }
}
