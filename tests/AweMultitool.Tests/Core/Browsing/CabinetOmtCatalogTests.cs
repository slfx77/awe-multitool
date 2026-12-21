// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using Xunit;

namespace AweMultitool.Tests.Core.Browsing;

public sealed class CabinetOmtCatalogTests
{
    [Fact]
    public async Task RecursiveSelectionKeepsDuplicateOccurrencesSeparateFromPreviewAndWholeExport()
    {
        var token = TestContext.Current.CancellationToken;
        var first = new byte[] { 1, 2, 3 };
        var second = new byte[] { 4, 5, 6 };
        using var omt = new OmtAssetSourceFixture(("Canv", 7, "same", first), ("Canv", 7, "same", second));
        var packed = await File.ReadAllBytesAsync(omt.FilePath, token);
        using var fixture = new CabinetFixture(("folder/test.omt", packed, true),
            ("folder/deep/test.omt", packed, true), ("folder/deep/test.omt", packed, true), ("other.bin", [42], false));
        await using var browser = new BrowserSession();
        await browser.ReplaceAsync(new InstallShieldAssetSource(fixture.Header, token), token);
        var catalog = new CabinetOmtCatalog(browser.Current!);
        var outer = catalog.OuterItems.Single(item => item.Reference.Path == "folder/test.omt");
        var unrelated = catalog.OuterItems.Single(item => item.Reference.Path == "other.bin");

        await catalog.SelectContentsAsync("folder", token);
        var children = await catalog.OpenContainerAsync(outer, token);
        Assert.Equal(9, catalog.CheckedCount);
        Assert.Equal(2, children.Count);
        Assert.NotEqual(children[0].Reference, children[1].Reference);
        Assert.Equal(children[0].Record!.OriginalPath, children[1].Record!.OriginalPath);
        Assert.All(children, child => Assert.Equal(browser.Current!.Source.Id, child.Reference.SourceId));
        Assert.True(catalog.IsChecked(children[0]));
        Assert.False(catalog.IsChecked(unrelated));

        var preview = await catalog.ReadPreviewAsync(unrelated, ReadBytesAsync, token);
        Assert.Equal(new byte[] { 42 }, preview);
        catalog.SetChecked(children[0], false);
        Assert.False(catalog.IsChecked(children[0]));
        Assert.True(catalog.IsChecked(children[1]));
        Assert.Equal(8, catalog.CheckedCount);
        await using var browserStream = await catalog.OpenReadAsync(children[1].Reference, token);
        Assert.True(browserStream.CanSeek);
        Assert.Equal(second, await ReadBytesAsync(browserStream, token));

        var checkedBefore = catalog.CaptureChecked();
        await using var focusedLease = browser.Current!.AcquireLease();
        var extractFocused = catalog.CaptureFocusedExport(children[0].BrowserEntry);
        var extracted = Assert.Single(await extractFocused(Path.Combine(fixture.Root, "focused"), token));
        Assert.Equal(children[0].Reference, extracted.Reference);
        Assert.Equal(first, await File.ReadAllBytesAsync(extracted.OutputPath, token));
        Assert.Equal(checkedBefore, catalog.CaptureChecked());

        var extractContainer = catalog.CaptureFocusedExport(outer.BrowserEntry);
        var packedResult = Assert.Single(await extractContainer(Path.Combine(fixture.Root, "focused-container"), token));
        Assert.Equal(outer.Reference, packedResult.Reference);
        Assert.Equal(packed, await File.ReadAllBytesAsync(packedResult.OutputPath, token));
        Assert.Equal(checkedBefore, catalog.CaptureChecked());

        var whole = await catalog.ExportAsync(false, Path.Combine(fixture.Root, "whole"), token);
        Assert.Equal(3, whole.Count);
        Assert.Equal(3, whole.Select(file => file.Reference.OccurrenceId).Distinct().Count());
        foreach (var file in whole) Assert.Equal(packed, await File.ReadAllBytesAsync(file.OutputPath, token));

        var expanded = await catalog.ExportAsync(true, Path.Combine(fixture.Root, "expanded"), token);
        Assert.Equal(5, expanded.Count);
        var surviving = Path.Combine(fixture.Root, "expanded", children[1].Reference.Path);
        Assert.Equal(second, await File.ReadAllBytesAsync(surviving, token));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "expanded", children[0].Reference.Path)));

        var recovery = Path.Combine(fixture.Root, "recovery");
        var existing = Path.Combine(recovery, outer.Reference.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        await File.WriteAllBytesAsync(existing, [99], token);
        var failures = new List<Exception>();
        await using var lease = browser.Current!.AcquireLease();
        var recoverable = catalog.CaptureExport(expandContainers: false, failures.Add);
        Assert.Equal(2, (await recoverable(recovery, token)).Count);
        Assert.Single(failures);
        Assert.Equal(new byte[] { 99 }, await File.ReadAllBytesAsync(existing, token));
    }

    [Fact]
    public async Task FailedDiscoveryNeverChecksOtherDescendantsAndReplacedSourceSuppressesLatePreview()
    {
        var token = TestContext.Current.CancellationToken;
        using var omt = new OmtAssetSourceFixture(("Canv", 7, "background", [1, 2, 3]));
        var packed = await File.ReadAllBytesAsync(omt.FilePath, token);
        using var fixture = new CabinetFixture(("folder/valid.omt", packed, true),
            ("folder/invalid.omt", [0, 1, 2], false), ("other.bin", [42], false));
        using var replacement = new CabinetFixture(("replacement.bin", [24], false));
        await using var browser = new BrowserSession();
        await browser.ReplaceAsync(new InstallShieldAssetSource(fixture.Header, token), token);
        var catalog = new CabinetOmtCatalog(browser.Current!);
        var unaffected = catalog.OuterItems.Single(item => item.Reference.Path == "other.bin");
        catalog.SetChecked(unaffected, true);

        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SelectContentsAsync("folder", token));
        Assert.Equal(1, catalog.CheckedCount);
        Assert.True(catalog.IsChecked(unaffected));
        await using var exportLease = browser.Current!.AcquireLease();
        var captured = catalog.CaptureExport(expandContainers: false);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var preview = catalog.ReadPreviewAsync(unaffected, async (stream, previewCancellation) =>
        {
            var bytes = await ReadBytesAsync(stream, previewCancellation);
            started.SetResult();
            await complete.Task.WaitAsync(token);
            return bytes;
        }, token);
        try
        {
            await started.Task.WaitAsync(token);
            await browser.ReplaceAsync(new InstallShieldAssetSource(replacement.Header, token), token);
        }
        finally
        {
            complete.TrySetResult();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preview);
        var result = Assert.Single(await captured(Path.Combine(fixture.Root, "retained"), token));
        Assert.Equal(unaffected.Reference, result.Reference);
        Assert.Equal(new byte[] { 42 }, await File.ReadAllBytesAsync(result.OutputPath, token));
    }

    private static async Task<byte[]> ReadBytesAsync(Stream input, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        await input.CopyToAsync(output, cancellationToken);
        return output.ToArray();
    }
}
