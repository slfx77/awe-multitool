using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks borrowed occurrence identity, cursor ownership and cancellation without reopening a container.</summary>
public sealed class OmSceneSourceBorrowingTests
{
    /// <summary>Retiring a borrower preserves admitted cursors and freezes metadata independently of the caller's list.</summary>
    [Fact]
    public async Task FrozenOccurrencesAndAdmittedCursorsRemainIndependentOfRetirement()
    {
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var entries = OmtFile.GetFileList(bytes).ToList();
        var original = entries.ToArray();
        var calls = 0;
        using var source = OmSceneSource.Borrow("catalog:original-omt", bytes.Length, entries,
            (entry, _) =>
            {
                calls++;
                return new MemoryStream(bytes, (int)entry.Offset, (int)entry.Size, writable: false);
            }, TestContext.Current.CancellationToken);
        entries.Reverse();
        entries.Clear();

        Assert.Equal("catalog:original-omt", source.Path);
        Assert.Equal(bytes.Length, source.Length);
        Assert.Equal(original.Length, source.Entries.Count);
        for (var index = 0; index < original.Length; index++)
        {
            Assert.Same(original[index], source.Entries[index]);
            Assert.Equal(index, source.GetOrdinal(original[index]));
        }
        Assert.Equal(0, calls);
        var foreign = OmtFile.GetFileList(bytes)[0];
        Assert.Throws<ArgumentException>(() => source.OpenRead(foreign, TestContext.Current.CancellationToken));
        Assert.Equal(0, calls);
        using var leaf = source.OpenRead(original[0], TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        var retirement = source.DisposeAsync();
        Assert.True(retirement.IsCompletedSuccessfully);
        await retirement;
        Assert.Throws<ObjectDisposedException>(() => source.OpenRead(original[0], TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
        Assert.True(leaf.CanRead);
        Assert.Equal(bytes[(int)original[0].Offset], leaf.ReadByte());
        Assert.Equal(original[0].Size, leaf.Length);
    }

    /// <summary>Canceled operation or source admission leaves ownership outside the borrower and closes failed cursors.</summary>
    [Fact]
    public void CancellationRejectsAdmissionAndDisposesUnpublishedCursor()
    {
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var entries = OmtFile.GetFileList(bytes);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        MemoryStream? unpublished = null;
        var calls = 0;
        using var source = OmSceneSource.Borrow("catalog:cancellation", bytes.Length, entries,
            (entry, token) =>
            {
                calls++;
                Assert.Equal(operation.Token, token);
                unpublished = new MemoryStream(bytes, (int)entry.Offset, (int)entry.Size, writable: false);
                operation.Cancel();
                return unpublished;
            }, lifetime.Token);

        Assert.Equal(operation.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
            source.OpenRead(entries[0], operation.Token)).CancellationToken);
        Assert.NotNull(unpublished);
        Assert.False(unpublished.CanRead);
        Assert.Equal(operation.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
            source.OpenRead(entries[0], operation.Token)).CancellationToken);
        Assert.Equal(1, calls);
        lifetime.Cancel();
        Assert.Equal(lifetime.Token, Assert.ThrowsAny<OperationCanceledException>(() =>
            source.OpenRead(entries[0], TestContext.Current.CancellationToken)).CancellationToken);
        Assert.ThrowsAny<OperationCanceledException>(() => OmSceneBuilder.BuildScene(source, "canceled",
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
    }

    /// <summary>Invalid borrowed occurrence lists and leaf extents fail before entering the model parser.</summary>
    [Fact]
    public void DuplicateOccurrencesAndUnboundedCursorsAreRejected()
    {
        var entry = new ArchiveEntry { Name = "shape", Directory = OmtFile.ShapeType, Size = 4 };
        var calls = 0;
        MemoryStream? rejected = null;
        Assert.Throws<ArgumentException>(() => OmSceneSource.Borrow("catalog:duplicate", 4, [entry, entry],
            (_, _) => throw new InvalidOperationException("Construction must not request leaf bytes."),
            TestContext.Current.CancellationToken));
        using var source = OmSceneSource.Borrow("catalog:bad-cursor", 4, [entry],
            (_, _) =>
            {
                calls++;
                rejected = new MemoryStream(new byte[5], writable: false);
                return rejected;
            }, TestContext.Current.CancellationToken);

        Assert.Throws<InvalidDataException>(() => source.OpenRead(entry, TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
        Assert.NotNull(rejected);
        Assert.False(rejected.CanRead);
    }
}
