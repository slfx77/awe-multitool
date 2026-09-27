using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using Microsoft.Win32.SafeHandles;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises production ASE and Granny texture lookup through bounded OMT reads.</summary>
public sealed class StreamedModelTextureTests
{
    private const string MeshStem = "__streamed_texture_fixture__";
    private const int CanvasId = 7;

    /// <summary>A tiny selected canvas produces identical texture data without allocating the unused container gap.</summary>
    /// <param name="granny">Whether the sibling Granny resolver or shape-anchored ASE resolver is exercised.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SparseContainerAllocationDependsOnSelectedCanvas(bool granny)
    {
        using var artwork = new OmtThumbnailFixture();
        using var fixture = CreateContainer(artwork.Payload);
        var expected = Assert.IsType<ModelTexture>(Resolve(fixture, granny));
        const int relocatedDirectory = 128 * 1024 * 1024;
        RelocateDirectory(fixture.FilePath, relocatedDirectory);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var actual = Assert.IsType<ModelTexture>(Resolve(fixture, granny));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(expected.PngBytes, actual.PngBytes);
        Assert.Equal((expected.Width, expected.Height, expected.HasTransparency, expected.HasSoftAlpha),
            (actual.Width, actual.Height, actual.HasTransparency, actual.HasSoftAlpha));
        Assert.Equal(expected.SourceChunkId, actual.SourceChunkId);
        Assert.True(new FileInfo(fixture.FilePath).Length > relocatedDirectory);
        Assert.True(allocated < 16 * 1024 * 1024,
            $"Resolving a 64-byte canvas in a sparse OMT allocated {allocated} bytes.");
        AssertExclusiveAccess(fixture.FilePath);
    }

    /// <summary>Cache identity observes consumed pixels while ignoring same-length edits to another canvas's pixel body.</summary>
    /// <param name="granny">Selects the production resolver whose exact-read transcript is checked.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FingerprintTracksSelectedPixelsButNotUnrelatedPixels(bool granny)
    {
        using var artwork = new OmtThumbnailFixture();
        using var fixture = new OmtAssetSourceFixture(
            (OmtFile.ShapeType, 1, MeshStem, new byte[4]),
            (OmtFile.CanvasType, CanvasId, "skin", artwork.Payload),
            (OmtFile.CanvasType, 8, "unrelated", artwork.Payload));
        var entries = OmtFile.GetFileList(File.ReadAllBytes(fixture.FilePath));
        var selected = entries.Single(entry => entry.Directory == OmtFile.CanvasType && entry.Id == CanvasId);
        var unrelated = entries.Single(entry => entry.Directory == OmtFile.CanvasType && entry.Id == 8);
        var timestamp = File.GetLastWriteTimeUtc(fixture.FilePath);
        var length = new FileInfo(fixture.FilePath).Length;
        var original = ResolveWithFingerprint(fixture, granny);

        WriteAt(fixture.FilePath, unrelated.Offset + 42, 0xAA);
        File.SetLastWriteTimeUtc(fixture.FilePath, timestamp);
        var unselectedEdit = ResolveWithFingerprint(fixture, granny);
        Assert.Equal(original.Hash, unselectedEdit.Hash);
        Assert.Equal(original.Texture.PngBytes, unselectedEdit.Texture.PngBytes);

        WriteAt(fixture.FilePath, selected.Offset + 42, 0xBB);
        File.SetLastWriteTimeUtc(fixture.FilePath, timestamp);
        var selectedEdit = ResolveWithFingerprint(fixture, granny);
        Assert.NotEqual(original.Hash, selectedEdit.Hash);
        Assert.NotEqual(original.Texture.PngBytes, selectedEdit.Texture.PngBytes);
        Assert.Equal(selectedEdit.Hash, ResolveWithFingerprint(fixture, granny).Hash);
        Assert.Equal(length, new FileInfo(fixture.FilePath).Length);
        AssertExclusiveAccess(fixture.FilePath);
    }

    /// <summary>Cancellation propagates before initial lookup and after the library has already resolved the same texture.</summary>
    /// <param name="granny">Selects the sibling or shape-anchored resolver.</param>
    /// <param name="warm">Whether a successful lookup precedes cancellation.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CanceledLookupDoesNotReturnCachedTextureOrRetainHandle(bool granny, bool warm)
    {
        using var artwork = new OmtThumbnailFixture();
        using var fixture = CreateContainer(artwork.Payload);
        var aseLibrary = new GameTextureLibrary(fixture.Root);
        var grannyLibrary = new GrannyTextureLibrary(fixture.Root);
        Func<CancellationToken, ModelTexture?> resolve = granny
            ? token => grannyLibrary.Resolve(Path.ChangeExtension(fixture.FilePath, ".gr2"), "skin.bmp", false, token)
            : token => aseLibrary.ResolveForMesh(MeshStem + ".ase", "skin.bmp", cancellationToken: token);
        if (warm) Assert.NotNull(resolve(TestContext.Current.CancellationToken));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var failure = Assert.ThrowsAny<OperationCanceledException>(() => resolve(canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        AssertExclusiveAccess(fixture.FilePath);
    }

    /// <summary>The stream directory preserves legacy duplicate-name suffixes instead of choosing an ambiguous bare name.</summary>
    /// <param name="granny">Selects the production resolver.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateCanvasesKeepChunkQualifiedNames(bool granny)
    {
        using var artwork = new OmtThumbnailFixture();
        var secondPixels = ChangedPixels(artwork.Payload);
        using var fixture = new OmtAssetSourceFixture(
            (OmtFile.ShapeType, 1, MeshStem, new byte[4]),
            (OmtFile.CanvasType, CanvasId, "skin", artwork.Payload),
            (OmtFile.CanvasType, 8, "skin", secondPixels));

        Assert.Null(Resolve(fixture, granny));
        var resolved = Assert.IsType<ModelTexture>(Resolve(fixture, granny, textureName: "skin_8.bmp"));

        Assert.Equal("skin_8", resolved.Name);
        Assert.Equal(8, resolved.SourceChunkId);
        Assert.Equal(OmtTextureSource.Encode(secondPixels, "canvas", TestContext.Current.CancellationToken).Png, resolved.PngBytes);
        AssertExclusiveAccess(fixture.FilePath);
    }

    /// <summary>ASE lookup ignores a same-name canvas without the mesh and selects the first matching container in path order.</summary>
    [Fact]
    public void AseContainerLookupRemainsShapeAnchoredAndOrdered()
    {
        using var artwork = new OmtThumbnailFixture();
        using var fixture = new OmtAssetSourceFixture(
            (OmtFile.ShapeType, 1, "different_mesh", new byte[4]),
            (OmtFile.CanvasType, CanvasId, "skin", ChangedPixels(artwork.Payload)));
        var unanchored = Path.Combine(fixture.Root, "a-unanchored.omt");
        File.Move(fixture.FilePath, unanchored);
        using var first = CreateContainer(artwork.Payload);
        using var later = CreateContainer(ChangedPixels(artwork.Payload));
        File.Copy(first.FilePath, Path.Combine(fixture.Root, "b-match.omt"));
        File.Copy(later.FilePath, Path.Combine(fixture.Root, "c-match.omt"));
        File.WriteAllText(Path.Combine(fixture.Root, "0-malformed.omt"), "not an OMT");

        var library = new GameTextureLibrary(fixture.Root);
        Assert.Null(library.Resolve("skin.bmp", TestContext.Current.CancellationToken));
        var resolved = Assert.IsType<ModelTexture>(library.ResolveForMesh(
            MeshStem + ".ase", "skin.bmp", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(OmtTextureSource.Encode(artwork.Payload, "canvas", TestContext.Current.CancellationToken).Png, resolved.PngBytes);
        AssertExclusiveAccess(unanchored);
        AssertExclusiveAccess(Path.Combine(fixture.Root, "b-match.omt"));
        AssertExclusiveAccess(Path.Combine(fixture.Root, "0-malformed.omt"));
    }

    /// <summary>Two different mesh anchors retain different same-name canvases when one library serves both previews.</summary>
    [Fact]
    public void AseTextureCacheKeepsContainerOccurrencesSeparate()
    {
        using var artwork = new OmtThumbnailFixture();
        using var fixture = CreateContainer(artwork.Payload);
        var secondPixels = ChangedPixels(artwork.Payload);
        using var other = new OmtAssetSourceFixture(
            (OmtFile.ShapeType, 1, MeshStem + "_other", new byte[4]),
            (OmtFile.CanvasType, CanvasId, "skin", secondPixels));
        var otherPath = Path.Combine(fixture.Root, "other.omt");
        File.Copy(other.FilePath, otherPath);
        var library = new GameTextureLibrary(fixture.Root);
        var token = TestContext.Current.CancellationToken;

        var first = Assert.IsType<ModelTexture>(library.ResolveForMesh(
            MeshStem + ".ase", "skin.bmp", cancellationToken: token));
        var second = Assert.IsType<ModelTexture>(library.ResolveForMesh(
            MeshStem + "_other.ase", "skin.bmp", cancellationToken: token));

        Assert.Equal(OmtTextureSource.Encode(artwork.Payload, "canvas", TestContext.Current.CancellationToken).Png, first.PngBytes);
        Assert.Equal(OmtTextureSource.Encode(secondPixels, "canvas", TestContext.Current.CancellationToken).Png, second.PngBytes);
        Assert.NotEqual(first.PngBytes, second.PngBytes);
        Assert.Same(first, library.ResolveForMesh(MeshStem + ".ase", "skin.bmp", cancellationToken: token));
        Assert.Same(second, library.ResolveForMesh(MeshStem + "_other.ase", "skin.bmp", cancellationToken: token));
        Assert.Null(library.Resolve("skin.bmp", token));
        AssertExclusiveAccess(fixture.FilePath);
        AssertExclusiveAccess(otherPath);
    }

    /// <summary>Granny keeps exact sibling names ahead of loose files and loose files ahead of its opt-in largest-canvas fallback.</summary>
    [Fact]
    public void GrannyRetainsExactLooseThenLargestSiblingPrecedence()
    {
        using var artwork = new OmtThumbnailFixture();
        var largerPixels = new byte[artwork.Payload.Length + 16];
        ChangedPixels(artwork.Payload).CopyTo(largerPixels, 0);
        using var fixture = new OmtAssetSourceFixture(
            (OmtFile.CanvasType, CanvasId, "skin", artwork.Payload),
            (OmtFile.CanvasType, 8, "largest", largerPixels));
        var loose = ImageWriter.WritePngToMemory(1, 1, [0x11, 0x22, 0x33, 0xFF]);
        File.WriteAllBytes(Path.Combine(fixture.Root, "skin.png"), loose);
        File.WriteAllBytes(Path.Combine(fixture.Root, "stale.png"), loose);

        var exact = Assert.IsType<ModelTexture>(Resolve(fixture, granny: true, allowFallback: true));
        Assert.Equal(CanvasId, exact.SourceChunkId);
        Assert.Equal(OmtTextureSource.Encode(artwork.Payload, "canvas", TestContext.Current.CancellationToken).Png, exact.PngBytes);
        var fromLoose = Assert.IsType<ModelTexture>(Resolve(fixture, granny: true, textureName: "stale.bmp", allowFallback: true));
        Assert.Equal((1, 1, -1), (fromLoose.Width, fromLoose.Height, fromLoose.SourceChunkId));
        Assert.Null(Resolve(fixture, granny: true, textureName: "missing.bmp"));
        var fallback = Assert.IsType<ModelTexture>(Resolve(fixture, granny: true, textureName: "missing.bmp", allowFallback: true));
        Assert.Equal("largest", fallback.Name);
        Assert.Equal(8, fallback.SourceChunkId);
        Assert.Equal(OmtTextureSource.Encode(largerPixels, "canvas", TestContext.Current.CancellationToken).Png, fallback.PngBytes);
        AssertExclusiveAccess(fixture.FilePath);
    }

    /// <summary>A malformed selected canvas returns no texture and releases the file for later repair or replacement.</summary>
    /// <param name="granny">Selects the resolver whose failure retirement is checked.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedCanvasDoesNotRetainContainer(bool granny)
    {
        using var fixture = CreateContainer("bad canvas"u8.ToArray());

        Assert.Null(Resolve(fixture, granny));

        AssertExclusiveAccess(fixture.FilePath);
    }

    /// <summary>Creates a tiny independent directory with the fixture mesh and one named material canvas.</summary>
    /// <param name="payload">The exact encoded canvas bytes, valid or intentionally malformed.</param>
    /// <returns>A fixture owning only its temporary root and source file.</returns>
    private static OmtAssetSourceFixture CreateContainer(byte[] payload) => new(
        (OmtFile.ShapeType, 1, MeshStem, new byte[4]),
        (OmtFile.CanvasType, CanvasId, "skin", payload));

    /// <summary>Resolves through a fresh production library so separate source revisions never share decoded cache entries.</summary>
    /// <param name="fixture">The real path-backed source directory.</param>
    /// <param name="granny">Selects sibling or shape-anchored lookup.</param>
    /// <param name="content">Optional observation transcript supplied to the production reader.</param>
    /// <param name="textureName">The original artist-style reference.</param>
    /// <param name="allowFallback">Whether Granny's single-material fallback is permitted.</param>
    /// <returns>The production texture or its existing absent result.</returns>
    private static ModelTexture? Resolve(OmtAssetSourceFixture fixture, bool granny,
        SourceReadFingerprint? content = null, string textureName = "skin.bmp", bool allowFallback = false) =>
        granny
            ? new GrannyTextureLibrary(fixture.Root, content).Resolve(
                Path.ChangeExtension(fixture.FilePath, ".gr2"), textureName, allowFallback, TestContext.Current.CancellationToken)
            : new GameTextureLibrary(fixture.Root, content: content).ResolveForMesh(
                MeshStem + ".ase", textureName, cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Closes all production observations before completing the exact-read digest.</summary>
    /// <param name="fixture">The current path-backed container revision.</param>
    /// <param name="granny">Selects the production resolver.</param>
    /// <returns>The decoded texture and available completed digest.</returns>
    private static (ModelTexture Texture, byte[] Hash) ResolveWithFingerprint(OmtAssetSourceFixture fixture, bool granny)
    {
        using var content = new SourceReadFingerprint(TestContext.Current.CancellationToken);
        var texture = Assert.IsType<ModelTexture>(Resolve(fixture, granny, content));
        Assert.True(content.Count > 0);
        return (texture, Assert.IsType<byte[]>(content.Complete()));
    }

    /// <summary>Changes a real nontransparent pixel while preserving the canvas header and encoded extent.</summary>
    /// <param name="payload">The unchanged source canvas.</param>
    /// <returns>A separately owned canvas with a changed red-channel byte.</returns>
    private static byte[] ChangedPixels(byte[] payload)
    {
        var changed = payload.ToArray();
        changed[42] ^= 0x5A;
        return changed;
    }

    /// <summary>Mutates exactly one existing byte without changing file length.</summary>
    /// <param name="path">The fixture-owned container.</param>
    /// <param name="offset">The independently known pixel byte location.</param>
    /// <param name="value">The replacement byte.</param>
    private static void WriteAt(string path, long offset, byte value)
    {
        using var output = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None);
        output.Position = offset;
        output.WriteByte(value);
    }

    /// <summary>Verifies that source observations and retained cursors have released every file handle.</summary>
    /// <param name="path">The fixture source that must be replaceable after resolution.</param>
    private static void AssertExclusiveAccess(string path)
    {
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Moves a tiny directory past a sparse gap without materializing or physically allocating the gap.</summary>
    /// <param name="path">A compact fixture whose payload offsets remain unchanged.</param>
    /// <param name="directoryOffset">The new logical directory position.</param>
    private static void RelocateDirectory(string path, int directoryOffset)
    {
        var compact = File.ReadAllBytes(path);
        var oldDirectory = BinaryPrimitives.ReadInt32BigEndian(compact.AsSpan(4));
        using var output = File.Open(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        if (OperatingSystem.IsWindows())
        {
            var sparse = DeviceIoControl(output.SafeFileHandle, 0x000900C4, 0, 0, 0, 0, out _, 0);
            Assert.SkipUnless(sparse, $"The fixture filesystem cannot create sparse files (Win32 {Marshal.GetLastPInvokeError()}).");
        }
        output.Write(compact.AsSpan(0, oldDirectory));
        output.Position = 4;
        Span<byte> offset = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(offset, directoryOffset);
        output.Write(offset);
        output.Position = directoryOffset;
        output.Write(compact.AsSpan(oldDirectory));
    }

    /// <summary>Marks only the Windows test fixture sparse so its unused logical extent consumes no payload-sized disk space.</summary>
    /// <param name="handle">The writable fixture handle.</param>
    /// <param name="controlCode">FSCTL_SET_SPARSE.</param>
    /// <param name="input">No input buffer.</param><param name="inputSize">Zero input bytes.</param>
    /// <param name="output">No output buffer.</param><param name="outputSize">Zero output bytes.</param>
    /// <param name="returned">The native returned byte count.</param><param name="overlapped">Null for synchronous execution.</param>
    /// <returns>Whether the filesystem accepted sparse allocation.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint controlCode,
        nint input, uint inputSize, nint output, uint outputSize, out uint returned, nint overlapped);
}
