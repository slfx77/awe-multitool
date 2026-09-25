using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Gen4;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks generation-4 format selection against established writers, safe output planning and source ownership.</summary>
public sealed class Gen4LevelExportOperationTests
{
    /// <summary>Text and JSON preserve existing document bytes and nested identity even when a level has no marked grid.</summary>
    /// <param name="asJson">Whether to select JSON instead of the text table.</param>
    /// <returns>Completion after exact output bytes and released source handles are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetadataMatchesEstablishedOperationWithoutGrid(bool asJson)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var bytes = Gen4StreamFixture.MixedLevel(marked: false);
        var source = await WriteSourceAsync(directory.Root, bytes, token);
        var output = Path.Combine(directory.Root, "selected");
        var relative = Path.Combine("area", "Levelfile", "room");
        var extension = asJson ? ".json" : ".txt";
        var expected = Path.Combine(directory.Root, "established" + extension);
        var document = LevelFile.Parse(bytes, Path.GetFileName(source));
        Assert.False(document.HasWalkGrid);
        Assert.True(await new EntityRecordExportOperation().ExecuteAsync(
            new EntityRecordExportRequest(document, expected, asJson), token));

        Assert.True(await new Gen4LevelExportOperation().ExecuteAsync(new Gen4LevelExportRequest(
            source, output, relative, asJson ? SceneExportFormat.Json : SceneExportFormat.Text), token));

        var destination = Path.Combine(output, Path.ChangeExtension(relative, extension));
        Assert.Equal(await File.ReadAllBytesAsync(expected, token), await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
        using var exclusive = File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.Length, exclusive.Length);
    }

    /// <summary>Metadata destinations drop traversal components and escape reserved names without touching an outside sentinel.</summary>
    /// <param name="asJson">Whether the safely planned suffix is JSON instead of text.</param>
    /// <returns>Completion after containment and exact destination identities are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RelativeMetadataPathsRemainInsideOutput(bool asJson)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var source = await WriteSourceAsync(directory.Root, Gen4StreamFixture.MixedLevel(), token);
        var output = Path.Combine(directory.Root, "selected");
        var extension = asJson ? ".json" : ".txt";
        var outside = Path.Combine(directory.Root, "outside", "_CON" + extension);
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        byte[] original = [0xff, 0x13, 0x37];
        await File.WriteAllBytesAsync(outside, original, token);

        Assert.True(await new Gen4LevelExportOperation().ExecuteAsync(new Gen4LevelExportRequest(
            source, output, "../outside/../CON.old", asJson ? SceneExportFormat.Json : SceneExportFormat.Text), token));

        Assert.Equal(Path.Combine(output, "outside", "_CON" + extension),
            Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories)));
        Assert.Equal(original, await File.ReadAllBytesAsync(outside, token));
    }

    /// <summary>Pre-canceled metadata work retains existing output and does not create staging files or keep a source handle.</summary>
    /// <param name="asJson">Whether the canceled representation is JSON instead of text.</param>
    /// <returns>Completion after original bytes, token identity and source availability are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationPreservesExistingMetadata(bool asJson)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var source = await WriteSourceAsync(directory.Root, Gen4StreamFixture.MixedLevel(), token);
        var output = Path.Combine(directory.Root, "selected");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, asJson ? "room.json" : "room.txt");
        byte[] original = [0xef, 0xbb, 0xbf, 0x00, 0xff];
        await File.WriteAllBytesAsync(destination, original, token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Gen4LevelExportOperation().ExecuteAsync(new Gen4LevelExportRequest(source, output, "room",
                asJson ? SceneExportFormat.Json : SceneExportFormat.Text), cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(original, await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output)));
        using var exclusive = File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Missing and malformed sources propagate item failures instead of reporting a no-grid skip.</summary>
    /// <param name="missing">Whether the source is absent rather than an invalid binary.</param>
    /// <param name="format">The image or metadata representation whose source read must report the failure.</param>
    /// <returns>Completion after failure type, unchanged output and malformed-source handle release are checked.</returns>
    [Theory]
    [InlineData(false, SceneExportFormat.Json)]
    [InlineData(true, SceneExportFormat.Json)]
    [InlineData(false, SceneExportFormat.Png)]
    [InlineData(true, SceneExportFormat.Png)]
    public async Task SourceFailuresPropagate(bool missing, SceneExportFormat format)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var source = Path.Combine(directory.Root, "source");
        if (!missing) source = await WriteSourceAsync(directory.Root, new byte[] { 1, 2, 3 }, token);
        var output = Path.Combine(directory.Root, "selected");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, format == SceneExportFormat.Png ? "room.png" : "room.json");
        byte[] original = [0x13, 0x37];
        await File.WriteAllBytesAsync(destination, original, token);
        var request = new Gen4LevelExportRequest(source, output, "room", format);
        var operation = new Gen4LevelExportOperation();

        if (missing) await Assert.ThrowsAsync<FileNotFoundException>(() => operation.ExecuteAsync(request, token));
        else await Assert.ThrowsAsync<InvalidDataException>(() => operation.ExecuteAsync(request, token));

        Assert.Equal(original, await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output)));
        if (!missing)
        {
            using var exclusive = File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(3, exclusive.Length);
        }
    }

    /// <summary>Omitting the format retains established PNG raster bytes and the existing false result for unmarked grids.</summary>
    /// <returns>Completion after decoded pixel parity, known nonzero cells and the no-grid result are checked.</returns>
    [Fact]
    public async Task DefaultFormatKeepsPngRasterAndUnmarkedSkip()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var source = await WriteSourceAsync(directory.Root, Gen4StreamFixture.MixedLevel(), token);
        var output = Path.Combine(directory.Root, "selected");
        var expectedRoot = Path.Combine(directory.Root, "established");
        var relative = Path.Combine("area", "room");
        Assert.True(await new Gen4GridExportOperation().ExecuteAsync(new Gen4GridExportRequest(source, expectedRoot, relative), token));

        Assert.True(await new Gen4LevelExportOperation().ExecuteAsync(new Gen4LevelExportRequest(source, output, relative), token));

        using var expected = Image.Load<Rgba32>(Path.Combine(expectedRoot, "area", "room.png"));
        using var actual = Image.Load<Rgba32>(Path.Combine(output, "area", "room.png"));
        Assert.Equal((512, 512), (actual.Width, actual.Height));
        var expectedPixels = new byte[512 * 512 * 4];
        var actualPixels = new byte[expectedPixels.Length];
        expected.CopyPixelDataTo(expectedPixels);
        actual.CopyPixelDataTo(actualPixels);
        Assert.Equal(expectedPixels, actualPixels);
        Assert.Equal(new Rgba32(0x4c, 0xaf, 0x50, 0xff), actual[0, 0]);
        Assert.Equal(new Rgba32(0x21, 0x96, 0xf3, 0xff), actual[2, 3]);
        Assert.Equal(new Rgba32(0x9c, 0x27, 0xb0, 0xff), actual[511, 511]);

        await File.WriteAllBytesAsync(source, Gen4StreamFixture.MixedLevel(marked: false), token);
        var unmarked = Path.Combine(directory.Root, "unmarked");
        Assert.False(await new Gen4LevelExportOperation().ExecuteAsync(new Gen4LevelExportRequest(source, unmarked, relative), token));
        Assert.False(Directory.Exists(unmarked));
    }

    /// <summary>Metadata publication failures propagate after source retirement and preserve the conflicting destination.</summary>
    /// <returns>Completion after staged cleanup and exclusive source reopening are checked.</returns>
    [Fact]
    public async Task PublicationFailureClosesSourceAndKeepsExistingContent()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var source = await WriteSourceAsync(directory.Root, Gen4StreamFixture.MixedLevel(), token);
        var output = Path.Combine(directory.Root, "selected");
        var blocked = Path.Combine(output, "room.json");
        Directory.CreateDirectory(blocked);
        var sentinel = Path.Combine(blocked, "keep");
        byte[] original = [0xff, 0x00];
        await File.WriteAllBytesAsync(sentinel, original, token);

        var error = await Record.ExceptionAsync(() => new Gen4LevelExportOperation().ExecuteAsync(
            new Gen4LevelExportRequest(source, output, "room", SceneExportFormat.Json), token));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal(original, await File.ReadAllBytesAsync(sentinel, token));
        Assert.Equal(blocked, Assert.Single(Directory.GetFileSystemEntries(output)));
        using var exclusive = File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>An unknown format is rejected instead of silently choosing a writer or opening the missing input.</summary>
    /// <returns>Completion after the argument failure and absent output tree are checked.</returns>
    [Fact]
    public async Task InvalidFormatIsRejectedBeforeOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var output = Path.Combine(directory.Root, "selected");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new Gen4LevelExportOperation().ExecuteAsync(
            new Gen4LevelExportRequest(Path.Combine(directory.Root, "missing"), output, "room", (SceneExportFormat)999),
            TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Writes a small independent level source below the existing test-owned directory lifetime.</summary>
    /// <param name="root">The owned fixture root.</param>
    /// <param name="bytes">The exact independently encoded source bytes.</param>
    /// <param name="cancellationToken">The test lifetime.</param>
    /// <returns>The exact captured source path.</returns>
    private static async Task<string> WriteSourceAsync(string root, byte[] bytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "source");
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        return path;
    }
}
