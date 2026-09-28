// SPDX-License-Identifier: 0BSD
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.CLI;

/// <summary>Preserves the actual scene command's late grid-write failure and original source lifetime.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class SceneGridExportCommandTests
{
    /// <summary>The command propagates a later write failure while retaining an earlier PNG and closing its source.</summary>
    [Fact]
    public void LaterGridFailureKeepsFirstOutputAndClosesOriginalSource()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var input = Path.Combine(directory.Root, "room.scn");
        var bytes = SceneGridExportFixture.SourceBytes();
        var next = SceneGridExportFixture.Grid(bytes.Length, 2, [4]).Data;
        var complete = new byte[bytes.Length + next.Length];
        bytes.CopyTo(complete, 0);
        next.Span.CopyTo(complete.AsSpan(bytes.Length));
        File.WriteAllBytes(input, complete);
        var output = Path.Combine(directory.Root, "grid");
        var blocked = Path.Combine(output, "room.grid1.png");
        Directory.CreateDirectory(blocked);
        var sentinel = Path.Combine(blocked, "keep");
        File.WriteAllText(sentinel, "unchanged");

        var error = Record.Exception(() => SceneCommand.Execute(input, null, null, output, false,
            TestContext.Current.CancellationToken));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        using var first = Image.Load<Rgba32>(Path.Combine(output, "room.grid0.png"));
        Assert.Equal(new Rgba32(0x4c, 0xaf, 0x50, 255), first[0, 0]);
        Assert.Equal("unchanged", File.ReadAllText(sentinel));
        Assert.Equal(2, Directory.GetFileSystemEntries(output).Length);
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(complete.Length, exclusive.Length);
    }
}
