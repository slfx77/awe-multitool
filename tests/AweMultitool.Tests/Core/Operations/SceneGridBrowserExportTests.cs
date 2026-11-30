// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks the native browser's grid route independently of scene art and preview state.</summary>
public sealed class SceneGridBrowserExportTests
{
    /// <summary>Complete-catalog grid exports preserve duplicate stems in relative folders even without drawable art.</summary>
    /// <returns>Completion after both output families and released source handles are checked.</returns>
    [Fact]
    public async Task RelativeFamiliesDoNotRequireCompanionArt()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "output");
        var operation = new SceneBrowserExportOperation();
        string[] areas = ["area-a", "area-b"];
        foreach (var area in areas)
        {
            var entry = await WriteSceneAsync(input, Path.Combine(area, "room.scn"), true, token);
            var request = new SceneBrowserExportRequest(new SceneExportRequest(entry, input, output,
                new SceneCompositorOptions(), requireDrawableArt: true, useRelativeLayout: true,
                format: SceneExportFormat.Grids));

            Assert.True(await operation.ExecuteAsync(request, token));

            Assert.True(File.Exists(Path.Combine(output, area, "room.grid0.png")));
            Assert.False(File.Exists(request.Destination));
            using var exclusive = File.Open(entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.Equal(312, exclusive.Length);
        }
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>A default-only scene returns the presenter's unchanged no-output result without creating the destination.</summary>
    /// <returns>Completion after the empty family and source retirement are checked.</returns>
    [Fact]
    public async Task DefaultGridDoesNotClaimAnExport()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var entry = await WriteSceneAsync(directory.Root, "room.scn", false, token);
        var output = Path.Combine(directory.Root, "output");
        var request = new SceneBrowserExportRequest(new SceneExportRequest(entry, directory.Root, output,
            new SceneCompositorOptions(), useRelativeLayout: true, format: SceneExportFormat.Grids));

        Assert.False(await new SceneBrowserExportOperation().ExecuteAsync(request, token));

        Assert.False(Directory.Exists(output));
        using var exclusive = File.Open(entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(312, exclusive.Length);
    }

    /// <summary>A retired source's canceled request never opens its scene or publishes a grid family.</summary>
    /// <returns>Completion after cancellation and unchanged source access are checked.</returns>
    [Fact]
    public async Task CanceledBrowserRequestDoesNotPublish()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var entry = await WriteSceneAsync(directory.Root, "room.scn", true, token);
        var output = Path.Combine(directory.Root, "output");
        var request = new SceneBrowserExportRequest(new SceneExportRequest(entry, directory.Root, output,
            new SceneCompositorOptions(), useRelativeLayout: true, format: SceneExportFormat.Grids));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SceneBrowserExportOperation().ExecuteAsync(request, cancellation.Token));

        Assert.False(Directory.Exists(output));
        using var exclusive = File.Open(entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(312, exclusive.Length);
    }

    /// <summary>The scene-specific representation cannot silently select a different Gen4 level output format.</summary>
    [Fact]
    public void Gen4RejectsSceneGridFamily()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Gen4LevelExportRequest("room.blk", "output", "room.blk", SceneExportFormat.Grids));
        Assert.Equal("format", error.ParamName);
    }

    /// <summary>Writes an actual generation-two scene with one default or authored four-by-four grid and missing art.</summary>
    /// <param name="root">The temporary source root.</param>
    /// <param name="relative">The source occurrence's relative path.</param>
    /// <param name="authored">Whether one cell distinguishes this grid from the stored empty default.</param>
    /// <param name="cancellationToken">The test lifetime for file publication.</param>
    /// <returns>The scene entry consumed by the real browser export operation.</returns>
    private static async Task<SceneEntry> WriteSceneAsync(string root, string relative, bool authored,
        CancellationToken cancellationToken)
    {
        var bytes = SceneFileSourceFixture.Create("generation2");
        Array.Resize(ref bytes, bytes.Length + 40);
        "DIRG"u8.CopyTo(bytes.AsSpan(272));
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(276), 2);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(280), 40);
        if (authored) bytes[296] = 1;
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        return new SceneEntry
        {
            Path = path,
            Stem = Path.GetFileNameWithoutExtension(path),
            RelativePath = relative,
            Generation = SceneGeneration.Generation2,
            ArtContainer = Path.Combine(root, "missing.omt")
        };
    }
}
