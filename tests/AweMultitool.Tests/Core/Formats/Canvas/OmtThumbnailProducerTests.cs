using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Caching;

namespace AweMultitool.Tests.Core.Formats.Canvas;

/// <summary>Verifies the actual OMT producer's persistent hits, pixel parity, identity and source ownership.</summary>
public sealed class OmtThumbnailProducerTests
{
    /// <summary>Both a real miss and a reopened hit stream a large eligible leaf without allocating its encoded extent.</summary>
    [Fact]
    public void EligibleLeafMissAndHitDoNotAllocateTheEncodedPayload()
    {
        using var fixture = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        // Warm fixed decoder/cache state with a distinct short-leaf key, outside either measurement.
        var expected = new OmtThumbnailProducer(fixture.Source, cache).Produce(fixture.Reference, 3, token);
        var reference = fixture.Reference with { Length = 8 * 1024 * 1024 };
        using (var output = new FileStream(fixture.Source.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            output.SetLength((long)reference.Offset + reference.Length);
            output.Position = reference.Offset;
            output.Write(fixture.Payload);
        }
        using var source = OmtTextureSource.Open(fixture.Source.Path);
        var producer = new OmtThumbnailProducer(source, cache);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var miss = producer.Produce(reference, 3, token);
        var missAllocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var reopened = new OmtThumbnailProducer(source,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory), OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("The padded leaf's persistent hit decoded again."));
        before = GC.GetAllocatedBytesForCurrentThread();
        var hit = reopened.Produce(reference, 3, token);
        var hitAllocated = GC.GetAllocatedBytesForCurrentThread() - before;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Eligible OMT leaf: payloadBytes={reference.Length}, missAllocatedBytes={missAllocated}, hitAllocatedBytes={hitAllocated}.");
        Assert.Equal((expected.Width, expected.Height), (miss.Width, miss.Height));
        Assert.Equal((expected.Width, expected.Height), (hit.Width, hit.Height));
        Assert.Equal(expected.Pixels.ToArray(), miss.Pixels.ToArray());
        Assert.Equal(expected.Pixels.ToArray(), hit.Pixels.ToArray());
        Assert.InRange(missAllocated, 0L, 2L * 1024 * 1024);
        Assert.InRange(hitAllocated, 0L, 2L * 1024 * 1024);
        Assert.Equal(2, Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Count());
        Assert.Equal(fixture.Payload, source.ReadPayload(fixture.Reference, token));
    }

    /// <summary>The pre-streaming binary identity and recipe still locate an already persisted thumbnail.</summary>
    [Fact]
    public void ExistingBinaryCacheIdentityIsReused()
    {
        using var fixture = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var reference = fixture.Reference;
        const int cellPixels = 3;
        using var identity = new MemoryStream();
        using (var writer = new BinaryWriter(identity, new UTF8Encoding(false, true), leaveOpen: true))
        {
            writer.Write("awt-omt-thumbnail-key-v1");
            writer.Write("awt-omcv-canvas-fit-v1");
            writer.Write(Path.GetFullPath(fixture.Source.Path));
            writer.Write(reference.SourcePath);
            writer.Write(reference.Name);
            writer.Write(reference.RelativeDirectory);
            writer.Write("companions:none");
            writer.Write((int)reference.Origin);
            writer.Write(reference.ChunkId);
            writer.Write(reference.Offset);
            writer.Write(reference.Length);
            writer.Write(cellPixels);
            writer.Write(SHA256.HashData(fixture.Payload));
        }
        var key = new ThumbnailCacheKey(identity.GetBuffer().AsSpan(0, checked((int)identity.Length)));
        var expected = CanvasThumbnailer.FitDecoded(fixture.Source.Decode(reference, token), cellPixels, token);
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory).TryOpen(token);
        Assert.NotNull(cache);
        Assert.True(cache.TryStore(key, expected, token));
        var producer = new OmtThumbnailProducer(fixture.Source,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory), OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("The pre-streaming cache entry was not reused."));

        var actual = producer.Produce(reference, cellPixels, token);

        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        Assert.Equal(expected.Pixels.ToArray(), actual.Pixels.ToArray());
        Assert.Single(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
    }

    /// <summary>Every decoder outcome retires the borrowed snapshot cursor while retaining the original source.</summary>
    /// <param name="outcome">Success, decode failure or cancellation after decoding the admitted snapshot.</param>
    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancellation")]
    public void SnapshotCursorIsDisposedAfterEveryDecoderOutcome(string outcome)
    {
        using var fixture = new OmtThumbnailFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Stream? observed = null;
        var producer = new OmtThumbnailProducer(fixture.Source,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory), OmtThumbnailProducer.RecipeVersion,
            (payload, name) =>
            {
                observed = payload;
                Assert.False(payload.CanWrite);
                Assert.Equal(0, payload.Position);
                if (outcome == "failure") throw new InvalidDataException("Synthetic snapshot decode failure.");
                var image = OmCvDecoder.Decode(payload, name, out _, cancellation.Token);
                if (outcome == "cancellation") cancellation.Cancel();
                return image;
            });

        if (outcome == "failure")
            Assert.Throws<InvalidDataException>(() => producer.Produce(fixture.Reference, 3, cancellation.Token));
        else if (outcome == "cancellation")
        {
            var error = Assert.Throws<OperationCanceledException>(() => producer.Produce(fixture.Reference, 3, cancellation.Token));
            Assert.Equal(cancellation.Token, error.CancellationToken);
        }
        else
            Assert.NotNull(producer.Produce(fixture.Reference, 3, cancellation.Token));

        Assert.NotNull(observed);
        Assert.False(observed.CanRead);
        Assert.Equal(fixture.Payload, fixture.Source.ReadPayload(fixture.Reference, TestContext.Current.CancellationToken));
        Assert.Equal(outcome == "success" ? 1 : 0,
            Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Count());
    }

    /// <summary>Reopening storage returns exact existing artwork and never invokes the decoder on a hit.</summary>
    /// <param name="cellPixels">A downscale or integer-upscale request.</param>
    /// <param name="fileBacked">Whether the source reads its exact leaf from a retained file handle.</param>
    [Theory]
    [InlineData(2, false)]
    [InlineData(96, false)]
    [InlineData(2, true)]
    [InlineData(96, true)]
    public void ReopenedHitSkipsDecodeAndPreservesCanvasThumbnailerPixels(int cellPixels, bool fileBacked)
    {
        using var fixture = new OmtThumbnailFixture(fileBacked);
        var expected = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), cellPixels, cancellationToken: TestContext.Current.CancellationToken);
        var producer = new OmtThumbnailProducer(fixture.Source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory));
        var first = producer.Produce(fixture.Reference, cellPixels, TestContext.Current.CancellationToken);
        var reopened = new OmtThumbnailProducer(fixture.Source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory),
            OmtThumbnailProducer.RecipeVersion, (_, _) => throw new InvalidOperationException("A cache hit decoded its source."));
        var hit = reopened.Produce(fixture.Reference, cellPixels, TestContext.Current.CancellationToken);
        Assert.Equal((expected.Width, expected.Height), (hit.Width, hit.Height));
        Assert.Equal(expected.Rgba, first.Pixels.ToArray());
        Assert.Equal(expected.Rgba, hit.Pixels.ToArray());
    }

    /// <summary>A backing-buffer change after fingerprinting cannot change the decoder input for that key.</summary>
    [Fact]
    public void HashAndDecodeUseOneOwnedSnapshot()
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        byte[]? observed = null;
        var producer = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) =>
            {
                if (observed is null) fixture.Container[fixture.Reference.Offset + fixture.Payload.Length - 1] ^= 255;
                observed = ReadSnapshot(payload);
                return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken);
            });
        var first = producer.Produce(fixture.Reference, 3, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.Payload, observed);
        Assert.NotEqual(fixture.Payload[^1], fixture.Container[fixture.Reference.Offset + fixture.Payload.Length - 1]);

        var changed = producer.Produce(fixture.Reference, 3, TestContext.Current.CancellationToken);
        Assert.NotEqual(first.Pixels.ToArray(), changed.Pixels.ToArray());
        Assert.Equal(fixture.Container.AsSpan(fixture.Reference.Offset, fixture.Reference.Length).ToArray(), observed);
        Assert.Equal(2, Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Count());
    }

    /// <summary>Fingerprinting and decoding use the already opened container even after its file is removed.</summary>
    [Fact]
    public void OpenedSourceNeverRereadsTheContainerFile()
    {
        using var fixture = new OmtThumbnailFixture();
        File.WriteAllBytes(fixture.Source.Path, fixture.Container);
        using var source = OmtTextureSource.Open(fixture.Source.Path);
        File.Delete(fixture.Source.Path);
        var producer = new OmtThumbnailProducer(source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory));
        Assert.NotNull(producer.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken));
        Assert.Equal(fixture.Payload, source.ReadPayload(fixture.Reference, TestContext.Current.CancellationToken));
        Assert.Equal(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken).Rgba, source.Decode(fixture.Reference, TestContext.Current.CancellationToken).Rgba);
    }

    /// <summary>A file replacement during decoding retains the original bytes and invalidates a newly opened source.</summary>
    [Fact]
    public void FileReplacementKeepsHashAndDecodeBoundToTheOpenedLeaf()
    {
        using var fixture = new OmtThumbnailFixture(fileBacked: true);
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var expected = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), 3, cancellationToken: TestContext.Current.CancellationToken);
        var replacement = fixture.Container.ToArray();
        replacement[fixture.Reference.Offset + fixture.Payload.Length - 1] ^= 255;
        byte[]? observed = null;
        var producer = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) =>
            {
                File.Move(fixture.Source.Path, Path.Combine(fixture.Root, "original.omt"));
                File.WriteAllBytes(fixture.Source.Path, replacement);
                observed = ReadSnapshot(payload);
                return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken);
            });

        var original = producer.Produce(fixture.Reference, 3, TestContext.Current.CancellationToken);

        Assert.Equal(fixture.Payload, observed);
        Assert.Equal(expected.Rgba, original.Pixels.ToArray());
        Assert.Equal(fixture.Payload, fixture.Source.ReadPayload(fixture.Reference, TestContext.Current.CancellationToken));
        var retained = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), 3, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(expected.Rgba, retained.Rgba);
        using var reopened = OmtTextureSource.Open(fixture.Source.Path);
        var decodes = 0;
        var changed = new OmtThumbnailProducer(reopened, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) => { decodes++; return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken); });
        var changedImage = changed.Produce(fixture.Reference, 3, TestContext.Current.CancellationToken);
        Assert.Equal(1, decodes);
        Assert.NotEqual(original.Pixels.ToArray(), changedImage.Pixels.ToArray());
        Assert.Equal(2, Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Count());
    }

    /// <summary>Disposing a source rejects later work while leaving owned artwork and reusable cache entries intact.</summary>
    [Fact]
    public void ArtworkOutlivesDisposedSourceAndReopenedFileReusesItsCache()
    {
        using var fixture = new OmtThumbnailFixture(fileBacked: true);
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new OmtThumbnailProducer(fixture.Source, cache);
        var artwork = producer.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        var expected = artwork.Pixels.ToArray();

        fixture.Source.Dispose();

        Assert.Throws<ObjectDisposedException>(() => producer.Produce(fixture.Reference, 96,
            TestContext.Current.CancellationToken));
        Assert.Equal(expected, artwork.Pixels.ToArray());
        using var reopened = OmtTextureSource.Open(fixture.Source.Path);
        var hit = new OmtThumbnailProducer(reopened, cache, OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("The reopened source did not reuse its cached artwork."))
            .Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        Assert.Equal(expected, hit.Pixels.ToArray());
        Assert.Single(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
    }

    /// <summary>An oversized padded leaf streams its small canvas without allocating the leaf or opening the cache.</summary>
    /// <param name="cacheEnabled">Whether persistent storage is configured but ineligible for this leaf.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileBackedIneligibleLeafDoesNotAllocateItsDeclaredPayload(bool cacheEnabled)
    {
        using var fixture = new OmtThumbnailFixture();
        var reference = fixture.Reference with { Length = OmtThumbnailProducer.MaximumCachedPayloadBytes + 1 };
        using (var output = new FileStream(fixture.Source.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            output.SetLength((long)reference.Offset + reference.Length);
            output.Position = reference.Offset;
            output.Write(fixture.Payload);
        }
        var expected = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), 3, cancellationToken: TestContext.Current.CancellationToken);
        var cache = cacheEnabled ? new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory) : null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        using var source = OmtTextureSource.Open(fixture.Source.Path);
        var producer = new OmtThumbnailProducer(source, cache, OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("The oversized leaf entered cached decoding."));

        var actual = producer.Produce(reference, 3, TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(expected.Rgba, actual.Pixels.ToArray());
        Assert.InRange(allocated, 0L, 4L * 1024 * 1024);
        Assert.False(Directory.Exists(fixture.CacheDirectory));
    }

    /// <summary>Changes in occurrence, source, requested size or recipe cannot reuse another result.</summary>
    /// <param name="field">The independently changed input that must invalidate persistence.</param>
    [Theory]
    [InlineData("path")]
    [InlineData("origin")]
    [InlineData("chunk")]
    [InlineData("offset")]
    [InlineData("length")]
    [InlineData("name")]
    [InlineData("size")]
    [InlineData("recipe")]
    public void CompleteIdentitySeparatesEveryOccurrenceAndRecipe(string field)
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var first = new OmtThumbnailProducer(fixture.Source, cache);
        first.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        var source = fixture.Source;
        var reference = fixture.Reference;
        var size = 96;
        var recipe = OmtThumbnailProducer.RecipeVersion;
        switch (field)
        {
            case "path":
                source = new OmtTextureSource(Path.Combine(fixture.Root, "another.omt"), fixture.Container);
                reference = reference with { SourcePath = source.Path };
                break;
            case "origin": reference = reference with { Origin = CanvasOrigin.Recovered }; break;
            case "chunk": reference = reference with { ChunkId = 43 }; break;
            case "offset":
                var relocated = new byte[fixture.Container.Length + 1];
                fixture.Payload.CopyTo(relocated, reference.Offset + 1);
                source = new OmtTextureSource(source.Path, relocated);
                reference = reference with { Offset = reference.Offset + 1 };
                break;
            case "name": reference = reference with { Name = "another" }; break;
            case "length": reference = reference with { Length = reference.Length + 1 }; break;
            case "size": size = 48; break;
            case "recipe": recipe += "-next"; break;
        }
        var decodes = 0;
        var changed = new OmtThumbnailProducer(source, cache, recipe,
            (payload, name) => { decodes++; return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken); });
        changed.Produce(reference, size, TestContext.Current.CancellationToken);
        Assert.Equal(1, decodes);
    }

    /// <summary>Literal delimiters cannot alias different partitions of occurrence labels and directories.</summary>
    [Fact]
    public void IdentityFieldsAreLengthPrefixed()
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var first = fixture.Reference with { Name = "a|b", RelativeDirectory = "c" };
        new OmtThumbnailProducer(fixture.Source, cache).Produce(first, 96, TestContext.Current.CancellationToken);
        var decodes = 0;
        var second = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) => { decodes++; return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken); });
        second.Produce(first with { Name = "a", RelativeDirectory = "b|c" }, 96, TestContext.Current.CancellationToken);
        Assert.Equal(1, decodes);
    }

    /// <summary>Pre-cancellation cannot initialize cache storage, and cancellation after decoding cannot publish.</summary>
    [Fact]
    public void CancellationPreventsPersistentPublication()
    {
        using var fixture = new OmtThumbnailFixture();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new OmtThumbnailProducer(fixture.Source, cache);
        Assert.Throws<OperationCanceledException>(() => producer.Produce(fixture.Reference, 96, cancellation.Token));
        Assert.False(Directory.Exists(fixture.CacheDirectory));

        using var duringDecode = new CancellationTokenSource();
        var interrupted = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) => { var image = OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken); duringDecode.Cancel(); return image; });
        Assert.Throws<OperationCanceledException>(() => interrupted.Produce(fixture.Reference, 96, duringDecode.Token));
        Assert.Empty(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
        Assert.NotNull(producer.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken));
    }

    /// <summary>Canceling a real cache-lease wait leaves the same owner able to persist and reopen exact artwork.</summary>
    /// <returns>Completion after the canceled worker drains and the same cache owner successfully retries.</returns>
    [Fact]
    public async Task CancellationDuringCacheInitializationKeepsOwnerReusable()
    {
        using var fixture = new OmtThumbnailFixture();
        Directory.CreateDirectory(fixture.CacheDirectory);
        using var held = new FileStream(Path.Combine(fixture.CacheDirectory, ".lease"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var token = cancellation.Token;
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var decodes = 0;
        var producer = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) => { Interlocked.Increment(ref decodes); return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken); });
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() => CompleteProduction(producer, fixture.Reference, completion, token))
            { IsBackground = true };

        worker.Start();
        try
        {
            // This worker performs no application wait before the production cache call. Observe that
            // call blocking before cancellation, instead of assuming a scheduled task has reached it.
            Assert.True(SpinWait.SpinUntil(() => completion.Task.IsCompleted ||
                (worker.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(1)));
            Assert.False(completion.Task.IsCompleted);

            await cancellation.CancelAsync();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                completion.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            Assert.Equal(token, error.CancellationToken);
            Assert.Equal(0, decodes);
            Assert.Null(cache.LastError);
            Assert.False(File.Exists(Path.Combine(fixture.CacheDirectory, ".configuration")));
            Assert.Empty(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
            Assert.Equal(fixture.Payload, fixture.Source.ReadPayload(fixture.Reference, TestContext.Current.CancellationToken));
        }
        finally
        {
            // Release contention even if an assertion fails, then drain before fixture storage or
            // the worker's cancellation source can be disposed. The assertion observes the failure.
            await cancellation.CancelAsync();
            await held.DisposeAsync();
            await completion.Task.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                ConfigureAwaitOptions.SuppressThrowing);
            worker.Join();
        }

        var retried = producer.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        Assert.Equal(1, decodes);
        Assert.Null(cache.LastError);
        Assert.Single(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
        var reopened = new OmtThumbnailProducer(fixture.Source,
            new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory), OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("A persisted retry decoded its source."));
        var hit = reopened.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        var expected = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), 96, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(expected.Rgba, retried.Pixels.ToArray());
        Assert.Equal(retried.Pixels.ToArray(), hit.Pixels.ToArray());
    }

    /// <summary>Unavailable optional storage preserves exact preview pixels and never changes the source.</summary>
    [Fact]
    public void CacheInitializationFailureFallsBackToTheRealDecoder()
    {
        using var fixture = new OmtThumbnailFixture();
        var blocked = Path.Combine(fixture.Root, "blocked");
        File.WriteAllText(blocked, "not a directory");
        var cache = new ApplicationThumbnailCache("AweMultitool", Path.Combine(blocked, "cache"));
        var actual = new OmtThumbnailProducer(fixture.Source, cache)
            .Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        var expected = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), 96, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(expected.Rgba, actual.Pixels.ToArray());
        Assert.NotNull(cache.LastError);
        Assert.Equal("not a directory", File.ReadAllText(blocked));
    }

    /// <summary>Oversized cache requests keep the old producer without opening the cache or invoking its decoder seam.</summary>
    [Fact]
    public void IneligibleCellPreservesExistingUncachedOutput()
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidOperationException("Ineligible artwork entered cached decoding."));
        var cell = OmtThumbnailProducer.MaximumCachedCellPixels + 1;
        var actual = producer.Produce(fixture.Reference, cell, TestContext.Current.CancellationToken);
        var expected = CanvasThumbnailer.Fit(fixture.Source.Decode(fixture.Reference, TestContext.Current.CancellationToken), cell, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        Assert.Equal(expected.Rgba, actual.Pixels.ToArray());
        Assert.False(Directory.Exists(fixture.CacheDirectory));
    }

    /// <summary>A large leaf with an otherwise valid small canvas keeps its former uncached preview behavior.</summary>
    [Fact]
    public void IneligiblePayloadPreservesExistingUncachedOutput()
    {
        using var fixture = new OmtThumbnailFixture();
        var container = new byte[OmtThumbnailProducer.MaximumCachedPayloadBytes + 18];
        fixture.Payload.CopyTo(container, 17);
        var source = new OmtTextureSource(fixture.Source.Path, container);
        var reference = fixture.Reference with { Length = OmtThumbnailProducer.MaximumCachedPayloadBytes + 1 };
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var actual = new OmtThumbnailProducer(source, cache).Produce(reference, 96, TestContext.Current.CancellationToken);
        var expected = CanvasThumbnailer.Fit(source.Decode(reference, TestContext.Current.CancellationToken), 96, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(expected.Rgba, actual.Pixels.ToArray());
        Assert.False(Directory.Exists(fixture.CacheDirectory));
    }

    /// <summary>A corrupt cached result is discarded and regenerated by the same real OMT decoding path.</summary>
    [Fact]
    public void CorruptPersistenceRegeneratesSuccessfulArtwork()
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var producer = new OmtThumbnailProducer(fixture.Source, cache);
        var original = producer.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        var entry = Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(entry, [1, 2, 3]);
        var decodes = 0;
        var retry = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (payload, name) => { decodes++; return OmCvDecoder.Decode(payload, name, out _, TestContext.Current.CancellationToken); });
        var regenerated = retry.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        Assert.Equal(1, decodes);
        Assert.Equal(original.Pixels.ToArray(), regenerated.Pixels.ToArray());
    }

    /// <summary>Clearing the shared application cache retains decoded artwork and borrowed source data.</summary>
    [Fact]
    public void ClearRetainsExistingImageAndSourceOwnership()
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var artwork = new OmtThumbnailProducer(fixture.Source, cache)
            .Produce(fixture.Reference, 96, TestContext.Current.CancellationToken);
        var pixels = artwork.Pixels.ToArray();
        Assert.True(cache.Clear(TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
        Assert.Equal(pixels, artwork.Pixels.ToArray());
        Assert.Equal(fixture.Payload, fixture.Source.ReadPayload(fixture.Reference, TestContext.Current.CancellationToken));
    }

    /// <summary>Malformed offsets and lengths fail before cache access or decoder execution.</summary>
    /// <param name="offset">The invalid source offset.</param>
    /// <param name="length">The invalid source length.</param>
    [Theory]
    [InlineData(-1, 64)]
    [InlineData(17, -1)]
    [InlineData(int.MaxValue, 64)]
    [InlineData(17, int.MaxValue)]
    public void InvalidRangesAreRejectedBeforeStorage(int offset, int length)
    {
        using var fixture = new OmtThumbnailFixture();
        var producer = new OmtThumbnailProducer(fixture.Source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory));
        Assert.Throws<InvalidDataException>(() => producer.Produce(fixture.Reference with { Offset = offset, Length = length },
            96, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(fixture.CacheDirectory));
    }

    /// <summary>A foreign source or loose-file occurrence cannot address the opened container's payload.</summary>
    [Fact]
    public void ForeignOccurrencesAreRejectedWithoutChangingSourceOwnership()
    {
        using var fixture = new OmtThumbnailFixture();
        var producer = new OmtThumbnailProducer(fixture.Source, new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory));
        Assert.Throws<ArgumentException>(() => producer.Produce(fixture.Reference with { SourcePath = "another.omt" }, 96, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => producer.Produce(fixture.Reference with { Origin = CanvasOrigin.LooseFile }, 96, TestContext.Current.CancellationToken));
        Assert.Equal(fixture.Payload, fixture.Source.ReadPayload(fixture.Reference, TestContext.Current.CancellationToken));
    }

    /// <summary>Failed decoding is never persisted as a negative cache entry.</summary>
    [Fact]
    public void DecodeFailureCanRetryWithoutPoisoningTheCache()
    {
        using var fixture = new OmtThumbnailFixture();
        var cache = new ApplicationThumbnailCache("AweMultitool", fixture.CacheDirectory);
        var failure = new OmtThumbnailProducer(fixture.Source, cache, OmtThumbnailProducer.RecipeVersion,
            (_, _) => throw new InvalidDataException("Synthetic decode failure."));
        Assert.Throws<InvalidDataException>(() => failure.Produce(fixture.Reference, 96, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(fixture.CacheDirectory, "*.thumb", SearchOption.AllDirectories));
        Assert.NotNull(new OmtThumbnailProducer(fixture.Source, cache).Produce(fixture.Reference, 96,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Observes the tiny existing fixture without advancing the borrowed decoder input.</summary>
    /// <param name="payload">The admitted immutable stream used by the real production path.</param>
    /// <returns>The fixture bytes, copied only for the existing snapshot-identity assertions.</returns>
    private static byte[] ReadSnapshot(Stream payload)
    {
        var bytes = new byte[checked((int)payload.Length)];
        payload.ReadExactly(bytes);
        payload.Position = 0;
        return bytes;
    }

    /// <summary>Captures the real producer's result or original failure on a dedicated, observable test worker.</summary>
    /// <param name="producer">The producer borrowing the tiny fixture source and shared cache owner.</param>
    /// <param name="reference">The exact fixture occurrence passed through the real production path.</param>
    /// <param name="completion">Receives the outcome for assertions and unconditional cleanup observation.</param>
    /// <param name="cancellationToken">The test-owned request token, retained until this worker has returned.</param>
    private static void CompleteProduction(OmtThumbnailProducer producer, CanvasRef reference,
        TaskCompletionSource completion, CancellationToken cancellationToken)
    {
        try
        {
            producer.Produce(reference, 96, cancellationToken);
            completion.TrySetResult();
        }
        catch (Exception error)
        {
            completion.TrySetException(error);
        }
    }
}
