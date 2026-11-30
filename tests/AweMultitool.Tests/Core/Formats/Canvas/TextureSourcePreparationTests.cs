using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Archives;
using Slfx77.Multitool.Core.Playback;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Exercises real retained texture inputs under the shared preparation ownership lifecycle.</summary>
public sealed class TextureSourcePreparationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AweMultitool.TexturePreparation." + Guid.NewGuid().ToString("N"));

    /// <summary>Creates private fixture storage for retained input handles and pathname replacements.</summary>
    public TextureSourcePreparationTests() => Directory.CreateDirectory(_root);

    /// <summary>Preparation refreshes stale scan offsets, then retains that input even when its pathname is replaced again.</summary>
    /// <returns>Completion after the owning result releases its retained container.</returns>
    [Fact]
    public async Task PathReplacementRefreshesMetadataAndRetainsTheOpenedInput()
    {
        var source = WriteSource("replace.omt", Container((32, Canvas(0x11), true)));
        var second = Container((192, Canvas(0x42), true));
        await File.WriteAllBytesAsync(source.Path, second, TestContext.Current.CancellationToken);
        await using var prepared = TextureSourcePreparation.Read(source, false, TestContext.Current.CancellationToken);
        var item = Assert.Single(prepared.Items);
        Assert.Equal(32, Assert.Single(source.Live).Offset);
        Assert.Equal(192, item.Offset);
        var retiredPath = Path.Combine(_root, "retained.omt");
        File.Move(source.Path, retiredPath);
        await File.WriteAllBytesAsync(source.Path, Container((416, Canvas(0x99), true)), TestContext.Current.CancellationToken);

        var image = prepared.Source.Decode(item, TestContext.Current.CancellationToken);

        Assert.Equal(0x42, image.Rgba[0]);
        Assert.Equal(192, Assert.Single(Assert.IsType<OmtTextureSource>(prepared.Source)
            .ReadLive(TestContext.Current.CancellationToken)).Offset);
        await prepared.DisposeAsync();
        AssertRetired(prepared);
        AssertExclusiveAccess(retiredPath);
    }

    /// <summary>Recovery appends unique candidates after live directory entries without sorting or duplicating live bytes.</summary>
    /// <returns>Completion after both prepared sources release their handles.</returns>
    [Fact]
    public async Task RecoveryPreservesOrderAndExcludesLiveDuplicates()
    {
        var source = WriteSource("recovered.omt", Container(
            (200, Canvas(0x33), true), (32, Canvas(0x11), false), (400, Canvas(0x33), false)));
        await using var liveOnly = TextureSourcePreparation.Read(source, false, TestContext.Current.CancellationToken);
        await using var recovered = TextureSourcePreparation.Read(source, true, TestContext.Current.CancellationToken);

        Assert.Equal(200, Assert.Single(liveOnly.Items).Offset);
        Assert.Equal([200, 32], recovered.Items.Select(item => item.Offset));
        Assert.Equal([CanvasOrigin.LiveChunk, CanvasOrigin.Recovered], recovered.Items.Select(item => item.Origin));
        Assert.All(recovered.Items, item => Assert.False(item.IsDuplicateOfLiveChunk));
        Assert.Equal(0x11, recovered.Source.Decode(recovered.Items[1], TestContext.Current.CancellationToken).Rgba[0]);
    }

    /// <summary>Unsupported mixed-asset recovery failures propagate and close the partially prepared input.</summary>
    [Fact]
    public void UnsupportedRecoveryReleasesPartialSource()
    {
        var unsupportedShape = StreamingOmtCarverFixture.Shape([], version: 3);
        var source = WriteSource("unsupported.omt", Container(
            (32, Canvas(0x22), true), (200, unsupportedShape, false)));

        Assert.Throws<NotSupportedException>(() => TextureSourcePreparation.Read(source, true, TestContext.Current.CancellationToken));

        AssertExclusiveAccess(source.Path);
    }

    /// <summary>A stale scan followed by an invalid replacement cannot leak the handle opened before directory validation.</summary>
    [Fact]
    public void FailedLiveDirectoryReadReleasesPartialSource()
    {
        var source = WriteSource("malformed.omt", Container((32, Canvas(0x11), true)));
        File.WriteAllBytes(source.Path, "invalid"u8.ToArray());

        Assert.Throws<InvalidDataException>(() => TextureSourcePreparation.Read(source, true, TestContext.Current.CancellationToken));

        AssertExclusiveAccess(source.Path);
    }

    /// <summary>A pre-canceled request neither reopens a missing pathname nor constructs a prepared result.</summary>
    [Fact]
    public void PreCanceledPreparationDoesNotOpenTheSource()
    {
        var source = WriteSource("canceled.omt", Container((32, Canvas(0x11), true)));
        File.Delete(source.Path);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() => TextureSourcePreparation.Read(source, false, canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        Assert.False(File.Exists(source.Path));
    }

    /// <summary>The shared preparation owner disposes a late successful result after a newer source is adopted.</summary>
    /// <returns>Completion after stale ownership cleanup and adopted source verification.</returns>
    [Fact]
    public async Task SharedOwnerRetiresSupersededSuccessfulPreparation()
    {
        var staleSource = WriteSource("stale.omt", Container((32, Canvas(0x11), true)));
        var currentSource = WriteSource("current.omt", Container((32, Canvas(0x22), true)));
        await using var stale = TextureSourcePreparation.Read(staleSource, false, TestContext.Current.CancellationToken);
        await using var current = TextureSourcePreparation.Read(currentSource, false, TestContext.Current.CancellationToken);
        await using var owner = new OwnedPreparation<TextureSourcePreparation>();
        var delayed = new TaskCompletionSource<TextureSourcePreparation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var staleAdopted = false;
        TextureSourcePreparation? adopted = null;
        var first = owner.RunAsync(_ => delayed.Task, _ => staleAdopted = true, TestContext.Current.CancellationToken);

        var currentAccepted = await owner.RunAsync(_ => Task.FromResult(current), result => adopted = result,
            TestContext.Current.CancellationToken);
        delayed.SetResult(stale);
        var staleAccepted = await first;

        Assert.True(currentAccepted);
        Assert.False(staleAccepted);
        Assert.False(staleAdopted);
        Assert.Same(current, adopted);
        AssertRetired(stale);
        AssertExclusiveAccess(staleSource.Path);
        Assert.Equal(0x22, current.Source.Decode(Assert.Single(current.Items), TestContext.Current.CancellationToken).Rgba[0]);
    }

    /// <summary>A factory completing successfully after cancellation cannot transfer its still-open input to the view.</summary>
    /// <returns>Completion after shared cancellation cleanup retires the real source.</returns>
    [Fact]
    public async Task SharedOwnerRetiresCanceledSuccessfulPreparation()
    {
        var source = WriteSource("canceled-result.omt", Container((32, Canvas(0x33), true)));
        await using var prepared = TextureSourcePreparation.Read(source, false, TestContext.Current.CancellationToken);
        await using var owner = new OwnedPreparation<TextureSourcePreparation>();
        using var canceled = new CancellationTokenSource();
        var delayed = new TaskCompletionSource<TextureSourcePreparation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adopted = false;
        var pending = owner.RunAsync(_ => delayed.Task, _ => adopted = true, canceled.Token);

        await canceled.CancelAsync();
        delayed.SetResult(prepared);
        Assert.False(await pending);

        Assert.False(adopted);
        AssertRetired(prepared);
        AssertExclusiveAccess(source.Path);
    }

    /// <summary>Shared shutdown waits for an already opened input to return before releasing it.</summary>
    /// <returns>Completion after the pending factory and its result have both drained.</returns>
    [Fact]
    public async Task SharedOwnerShutdownDrainsLatePreparedSource()
    {
        var source = WriteSource("shutdown.omt", Container((32, Canvas(0x33), true)));
        await using var prepared = TextureSourcePreparation.Read(source, false, TestContext.Current.CancellationToken);
        await using var owner = new OwnedPreparation<TextureSourcePreparation>();
        var delayed = new TaskCompletionSource<TextureSourcePreparation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adopted = false;
        var pending = owner.RunAsync(_ => delayed.Task, _ => adopted = true, TestContext.Current.CancellationToken);

        var shutdown = owner.DisposeAsync().AsTask();
        var completedBeforeFactory = shutdown.IsCompleted;
        delayed.SetResult(prepared);
        await shutdown;

        Assert.False(completedBeforeFactory);
        Assert.False(await pending);
        Assert.False(adopted);
        AssertRetired(prepared);
        AssertExclusiveAccess(source.Path);
    }

    /// <summary>The stateless loose source preserves scanned occurrence order and remains usable after result disposal.</summary>
    /// <returns>Completion after no-op disposal is checked against the shared singleton.</returns>
    [Fact]
    public async Task LoosePreparationKeepsReferencesAndDoesNotRetireTheSingleton()
    {
        CanvasRef[] references =
        [
            new() { SourcePath = "z.png", Name = "z", Origin = CanvasOrigin.LooseFile },
            new() { SourcePath = "a.png", Name = "a", Origin = CanvasOrigin.LooseFile }
        ];
        var source = new CanvasSource { Path = "", DisplayName = "Loose files", IsLooseFiles = true, Live = references };
        await using var prepared = TextureSourcePreparation.Read(source, true, TestContext.Current.CancellationToken);

        Assert.Same(LooseTextureSource.Instance, prepared.Source);
        Assert.Equal(references, prepared.Items);
        await prepared.DisposeAsync();

        Assert.True(LooseTextureSource.Instance.Owns(references[0]));
    }

    /// <summary>Writes an independent fixture and captures the metadata a prior source scan would retain.</summary>
    /// <param name="name">A filename inside this fixture's private directory.</param>
    /// <param name="bytes">Complete independently encoded container bytes.</param>
    /// <returns>The scanned source without an open handle.</returns>
    private CanvasSource WriteSource(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return new CanvasSource
        {
            Path = path,
            DisplayName = name,
            IsLooseFiles = false,
            Live = CanvasCatalog.ReadLive(path, bytes)
        };
    }

    /// <summary>Creates a valid canvas with a distinct first-pixel red channel for retained-input verification.</summary>
    /// <param name="red">The first source pixel's red channel.</param>
    /// <returns>A valid independently encoded canvas.</returns>
    private static byte[] Canvas(byte red)
    {
        var bytes = StreamingOmtCarverFixture.Canvas([]);
        bytes[34] = red;
        return bytes;
    }

    /// <summary>Writes explicit live and recovered extents and labels live entries as canvases.</summary>
    /// <param name="chunks">Payload positions and directory membership.</param>
    /// <returns>The independent OMT bytes.</returns>
    private static byte[] Container(params (int Offset, byte[] Bytes, bool Live)[] chunks)
    {
        var bytes = StreamingOmtCarverFixture.Container(chunks);
        var directory = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(4));
        "Canv"u8.CopyTo(bytes.AsSpan(directory + 4));
        return bytes;
    }

    /// <summary>Verifies that a returned stale result rejects further reads from its owned container.</summary>
    /// <param name="prepared">The result whose disposal has completed.</param>
    private static void AssertRetired(TextureSourcePreparation prepared)
    {
        var source = Assert.IsType<OmtTextureSource>(prepared.Source);
        Assert.Throws<ObjectDisposedException>(() => source.ReadLive());
    }

    /// <summary>Verifies no retained handle still denies exclusive read/write access after retirement or failure.</summary>
    /// <param name="path">The exact fixture input pathname.</param>
    private static void AssertExclusiveAccess(string path)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanRead);
    }

    /// <summary>Deletes only this test's verified temporary descendant after all retained sources have been disposed.</summary>
    public void Dispose() => Directory.Delete(ValidatedRoot(), recursive: true);

    /// <summary>Validates the exact owned fixture directory before permitting recursive cleanup.</summary>
    /// <returns>The existing private temporary path.</returns>
    /// <exception cref="InvalidOperationException">The path no longer identifies this fixture's temporary descendant.</exception>
    private string ValidatedRoot()
    {
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(_root).StartsWith(parent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(_root).StartsWith("AweMultitool.TexturePreparation.", StringComparison.Ordinal))
            throw new InvalidOperationException("Texture preparation fixture escaped its temporary directory.");
        return _root;
    }
}
