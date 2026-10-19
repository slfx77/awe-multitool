// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact source-name material binding, bounded retention and existing loose/archive ownership.</summary>
public sealed class GrnOmtMaterialCatalogTests
{
    /// <summary>Each admitted material type preserves raw source values and exact occurrence after source retirement.</summary>
    /// <param name="type">One verified revision-one material variant.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void BindingPreservesOriginalOccurrenceWithoutReadingUnrelatedBodies(int type)
    {
        var material = Material((short)type);
        var original = material.ToArray();
        var bytes = Container([("registered_skin", material, -17)], ignoredLength: 8192);
        using var input = new ObservedInput(bytes);
        var reference = new AssetReference("fixture", "models/body.omt", "member:7");
        var containerDigest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var catalog = GrnOmtMaterialCatalog.Read(input, reference.ToString(), reference, containerDigest,
            TestContext.Current.CancellationToken);
        var binding = Assert.IsType<GrnOmtMaterialBinding>(catalog.Resolve("registered_skin",
            TestContext.Current.CancellationToken));

        Assert.Equal(0, input.Position);
        Assert.True(input.CanRead);
        Assert.DoesNotContain(input.Reads, range => range.Offset < 8200 && range.Offset + range.Count > 8);
        bytes.AsSpan().Clear();
        input.Dispose();
        Assert.Equal(original, binding.OriginalBytes.ToArray());
        Assert.Equal("registered_skin", binding.Material.Name);
        Assert.Equal(type, binding.Material.MaterialType);
        Assert.Equal(1, binding.Material.Version);
        Assert.Equal((ushort)0x8001, Assert.IsType<OmMaterialSource>(
            binding.Material.Source).NoFogFlag);
        Assert.Equal(-17, binding.ChunkId);
        Assert.Equal(1, binding.DirectoryOrdinal);
        Assert.Equal(8200, binding.Location.ByteOffset);
        Assert.Equal(material.Length, binding.Location.ByteLength);
        Assert.Equal(reference, binding.Location.AssetReference);
        Assert.Equal(containerDigest, binding.ContainerSha256);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(original)), binding.PayloadSha256);
    }

    /// <summary>Registration lookup never substitutes artist texture filenames, case folding or model basenames.</summary>
    /// <param name="name">An unregistered alias that resembles the exact declared name.</param>
    [Theory]
    [InlineData("body")]
    [InlineData("registered_skin.bmp")]
    [InlineData("REGISTERED_SKIN")]
    public void RegistrationLookupDoesNotGuess(string name)
    {
        using var input = new MemoryStream(Container([("registered_skin", Material(1), 1)]));
        var catalog = GrnOmtMaterialCatalog.Read(input, "fixture:body.omt", null, null,
            TestContext.Current.CancellationToken);

        Assert.Null(catalog.Resolve(name, TestContext.Current.CancellationToken));
        Assert.NotNull(catalog.Resolve("registered_skin", TestContext.Current.CancellationToken));
    }

    /// <summary>Duplicate original names reject even when different numeric IDs would make extraction labels unique.</summary>
    [Fact]
    public void DuplicateOriginalNamesRejectWithoutSuffixGuess()
    {
        using var input = new MemoryStream(Container([("skin", Material(0), 1), ("skin", Material(1), 2)]));

        var error = Assert.Throws<InvalidDataException>(() => GrnOmtMaterialCatalog.Read(input,
            "fixture:body.omt", null, null, TestContext.Current.CancellationToken));

        Assert.Contains("ambiguous", error.Message, StringComparison.Ordinal);
        Assert.True(input.CanRead);
        Assert.Equal(0, input.Position);
    }

    /// <summary>Unsupported containers reject before directory interpretation; an unsupported named material remains explicit.</summary>
    /// <param name="context">The original context outside the admitted source contract.</param>
    [Theory]
    [InlineData("0MFS")]
    [InlineData("0MF3")]
    [InlineData("material-revision")]
    [InlineData("material-type")]
    public void UnsupportedContextIsNotReportedAsMissing(string context)
    {
        var payload = Material(1);
        if (context == "material-revision")
        {
            BinaryPrimitives.WriteInt16BigEndian(payload, 2);
        }
        if (context == "material-type")
        {
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(2), 3);
        }
        var bytes = Container([("skin", payload, 1)]);
        if (context.StartsWith("0MF", StringComparison.Ordinal))
        {
            Encoding.ASCII.GetBytes(context).CopyTo(bytes, 0);
        }
        using var input = new MemoryStream(bytes);
        if (context.StartsWith("0MF", StringComparison.Ordinal))
        {
            Assert.Throws<NotSupportedException>(() => GrnOmtMaterialCatalog.Read(input, "fixture:body.omt", null,
                null, TestContext.Current.CancellationToken));
        }
        else
        {
            var catalog = GrnOmtMaterialCatalog.Read(input, "fixture:body.omt", null, null,
                TestContext.Current.CancellationToken);
            Assert.Throws<NotSupportedException>(() => catalog.Resolve("skin", TestContext.Current.CancellationToken));
            Assert.Null(catalog.Resolve("absent", TestContext.Current.CancellationToken));
        }
    }

    /// <summary>Per-payload, aggregate retention and entry-count limits reject bounded synthetic inputs.</summary>
    /// <param name="limit">The independently exceeded admission boundary.</param>
    [Theory]
    [InlineData("payload")]
    [InlineData("aggregate")]
    [InlineData("entries")]
    public void CatalogAdmissionRemainsBounded(string limit)
    {
        var count = limit switch
        {
            "entries" => GrnOmtMaterialCatalog.MaximumEntries + 1,
            "aggregate" => 17,
            _ => 1
        };
        var payload = Material(0);
        if (limit == "payload")
        {
            Array.Resize(ref payload, 1024 * 1024 + 1);
        }
        if (limit == "aggregate")
        {
            Array.Resize(ref payload, 512 * 1024);
        }
        var entries = new (string, byte[], int)[count];
        for (var index = 0; index < entries.Length; index++)
        {
            entries[index] = ($"skin{index}", payload, index);
        }
        using var input = new MemoryStream(Container(entries));

        if (limit == "payload")
        {
            Assert.Throws<InvalidDataException>(() => GrnOmtMaterialCatalog.Read(input, "fixture:body.omt", null,
                null, TestContext.Current.CancellationToken));
        }
        else
        {
            Assert.Throws<NotSupportedException>(() => GrnOmtMaterialCatalog.Read(input, "fixture:body.omt", null,
                null, TestContext.Current.CancellationToken));
        }
        Assert.True(input.CanRead);
        Assert.Equal(0, input.Position);
    }

    /// <summary>Pre-admission and an actual material-read cancellation preserve the token without owning the source.</summary>
    /// <param name="preCanceled">Whether no source read should occur.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellationRetainsBorrowedSourceAndOriginalToken(bool preCanceled)
    {
        using var input = new ObservedInput(Container([("skin", Material(1), 1)]));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        input.AfterRead = (offset, _) =>
        {
            if (offset == 8)
            {
                cancellation.Cancel();
            }
        };
        if (preCanceled)
        {
            cancellation.Cancel();
        }

        var error = Assert.ThrowsAny<OperationCanceledException>(() => GrnOmtMaterialCatalog.Read(input,
            "fixture:body.omt", null, null, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        if (preCanceled)
        {
            Assert.Empty(input.Reads);
        }
        Assert.True(input.CanRead);
        Assert.Equal(0, input.Position);
    }

    /// <summary>Archive resolution reuses the exact retained sibling, full digest and caller-owned source.</summary>
    [Fact]
    public async Task ArchiveResolverReusesExactSiblingAndOwnsOnlyMaterialCopies()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var bytes = Container([("skin", Material(2), 19)]);
        var sibling = source.Add("models/body.omt", bytes, "member:7");
        source.Add("other/body.omt", Container([("skin", Material(0), 9)]));
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var textures = new GrannyModelSourceTextures(new(model, input, cache), false,
            TestContext.Current.CancellationToken);
        GrnOmtMaterialBinding binding;
        using (textures)
        {
            binding = Assert.IsType<GrnOmtMaterialBinding>(textures.ResolveMaterial("skin"));
            Assert.Same(binding, textures.ResolveMaterial("skin"));
            Assert.Equal(sibling.Reference, Assert.Single(source.Opened));
            Assert.Equal(sibling.Reference, binding.Location.AssetReference);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), binding.ContainerSha256);
        }
        Assert.Equal(Material(2), binding.OriginalBytes.ToArray());
        Assert.False(source.Disposed);
        Assert.True(input.CanRead);
    }

    /// <summary>Two same-path archive siblings remain separate occurrences and reject before any payload opens.</summary>
    [Fact]
    public async Task ArchiveResolverRejectsDuplicateSiblingOccurrences()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var bytes = Container([("skin", Material(0), 1)]);
        source.Add("models/body.omt", bytes, "member:1");
        source.Add("models/body.omt", bytes, "member:2");
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.Throws<InvalidDataException>(() => textures.ResolveMaterial("skin"));

        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Loose same-path changes invalidate the bounded current-model cache and its material read fingerprint.</summary>
    [Fact]
    public void LooseResolverInvalidatesChangedSiblingAndFingerprintsMaterialBytes()
    {
        var directory = Path.GetFullPath(Path.Combine("TestOutput", $"grn-omt-material-{Guid.NewGuid():N}"));
        var sibling = Path.Combine(directory, "body.omt");
        var model = Path.Combine(directory, "body.grn");
        try
        {
            Directory.CreateDirectory(directory);
            var payload = Material(0);
            File.WriteAllBytes(sibling, Container([("skin", payload, 1)]));
            var library = new GrannyTextureLibrary(directory);
            using var firstFingerprint = new SourceReadFingerprint(TestContext.Current.CancellationToken);
            var firstObserved = new GrannyTextureLibrary(directory, firstFingerprint);
            Assert.NotNull(firstObserved.ResolveMaterial(model, "skin", TestContext.Current.CancellationToken));
            var firstDigest = Assert.IsType<byte[]>(firstFingerprint.Complete());
            var before = Assert.IsType<GrnOmtMaterialBinding>(library.ResolveMaterial(model, "skin",
                TestContext.Current.CancellationToken));
            Assert.Same(before, library.ResolveMaterial(model, "skin", TestContext.Current.CancellationToken));
            var originalWriteTime = File.GetLastWriteTimeUtc(sibling);
            payload[11] ^= 1;
            File.WriteAllBytes(sibling, Container([("skin", payload, 1)]));
            File.SetLastWriteTimeUtc(sibling, originalWriteTime.AddSeconds(2));
            var after = Assert.IsType<GrnOmtMaterialBinding>(library.ResolveMaterial(model, "skin",
                TestContext.Current.CancellationToken));
            Assert.NotSame(before, after);
            Assert.NotEqual(before.PayloadSha256, after.PayloadSha256);
            Assert.Null(after.ContainerSha256);
            using var secondFingerprint = new SourceReadFingerprint(TestContext.Current.CancellationToken);
            var fresh = new GrannyTextureLibrary(directory, secondFingerprint);
            Assert.NotNull(fresh.ResolveMaterial(model, "skin", TestContext.Current.CancellationToken));
            Assert.NotEqual(firstDigest, Assert.IsType<byte[]>(secondFingerprint.Complete()));
            using var released = new FileStream(sibling, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(released.CanWrite);
            Assert.Null(fresh.ResolveMaterial(Path.Combine(directory, "absent.grn"), "skin",
                TestContext.Current.CancellationToken));
        }
        finally
        {
            if (File.Exists(sibling))
            {
                File.Delete(sibling);
            }
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory);
            }
        }
    }

    /// <summary>A new model request rereads changed shading bytes even when pathname, size and timestamps are preserved.</summary>
    [Fact]
    public void ResetMaterialContextRereadsSamePathWithRestoredTimestamps()
    {
        var directory = Path.GetFullPath(Path.Combine("TestOutput", $"grn-omt-reset-{Guid.NewGuid():N}"));
        var sibling = Path.Combine(directory, "body.omt");
        var model = Path.Combine(directory, "body.grn");
        try
        {
            Directory.CreateDirectory(directory);
            var original = Material(2);
            BinaryPrimitives.WriteUInt16BigEndian(original.AsSpan(36), 0);
            File.WriteAllBytes(sibling, Container([("skin", original, 1)]));
            var originalWrite = File.GetLastWriteTimeUtc(sibling);
            var originalCreation = File.GetCreationTimeUtc(sibling);
            var originalLength = new FileInfo(sibling).Length;
            var library = new GrannyTextureLibrary(directory);
            var before = Assert.IsType<GrnOmtMaterialBinding>(library.ResolveMaterial(model, "skin",
                TestContext.Current.CancellationToken));
            var beforeSource = Assert.IsType<OmMaterialSource>(before.Material.Source);
            Assert.Equal((ushort)0, beforeSource.ShadedFlag);

            var changed = original.ToArray();
            BinaryPrimitives.WriteUInt16BigEndian(changed.AsSpan(36), 1);
            File.WriteAllBytes(sibling, Container([("skin", changed, 1)]));
            if (File.GetCreationTimeUtc(sibling) != originalCreation)
            {
                File.SetCreationTimeUtc(sibling, originalCreation);
            }
            File.SetLastWriteTimeUtc(sibling, originalWrite);
            Assert.Equal(originalLength, new FileInfo(sibling).Length);
            Assert.Equal(originalWrite, File.GetLastWriteTimeUtc(sibling));
            Assert.Equal(originalCreation, File.GetCreationTimeUtc(sibling));

            library.ResetMaterialContext();
            var after = Assert.IsType<GrnOmtMaterialBinding>(library.ResolveMaterial(model, "skin",
                TestContext.Current.CancellationToken));

            Assert.Equal((ushort)1, Assert.IsType<OmMaterialSource>(after.Material.Source).ShadedFlag);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(changed)), after.PayloadSha256);
            Assert.Equal(changed, after.OriginalBytes.ToArray());
            Assert.NotSame(before, after);
            Assert.NotEqual(before.PayloadSha256, after.PayloadSha256);
            Assert.Equal(original, before.OriginalBytes.ToArray());
            Assert.Equal((ushort)0, beforeSource.ShadedFlag);
        }
        finally
        {
            if (File.Exists(sibling))
            {
                File.Delete(sibling);
            }
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory);
            }
        }
    }

    /// <summary>Builds independently chosen revision-one fields, including unknown flag bits and a complete trailer.</summary>
    /// <param name="type">The verified source material variant.</param><returns>The exact source payload.</returns>
    private static byte[] Material(short type)
    {
        var fields = type switch
        {
            0 => 16,
            1 => 36,
            _ => 40
        };
        var bytes = new byte[fields + 2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(2), type);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), 0x3E800000);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(8), 0x8001);
        for (var offset = 10; offset < (type == 0 ? 16 : 34); offset += 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset), (ushort)(offset * 257));
        }
        if (type != 0)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(34), 0xFF01);
        }
        if (type == 2)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(36), 0x8002);
        }
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(fields), 3);
        return bytes;
    }

    /// <summary>Writes a small source directory with exact original names and optional unrelated payload space.</summary>
    /// <param name="materials">The independent material names, payloads and chunk IDs.</param>
    /// <param name="ignoredLength">An unrelated body that catalog admission must never read.</param>
    /// <returns>A complete 0MF2 container with original-order material occurrences.</returns>
    private static byte[] Container((string Name, byte[] Payload, int Id)[] materials, int ignoredLength = 0)
    {
        using var output = new MemoryStream();
        output.Write("0MF2"u8);
        WriteUInt32(output, 0);
        if (ignoredLength != 0)
        {
            output.Write(new byte[ignoredLength]);
        }
        var offsets = new int[materials.Length];
        for (var index = 0; index < materials.Length; index++)
        {
            offsets[index] = (int)output.Position;
            output.Write(materials[index].Payload);
        }
        var directory = (int)output.Position;
        WriteUInt32(output, ignoredLength == 0 ? 1u : 2u);
        if (ignoredLength != 0)
        {
            output.Write("JUNK"u8);
            WriteUInt32(output, 1);
            WriteUInt32(output, 77);
            WriteUInt32(output, 8);
            WriteUInt32(output, (uint)ignoredLength);
            WriteName(output, "unrelated");
        }
        output.Write("3DMa"u8);
        WriteUInt32(output, (uint)materials.Length);
        for (var index = 0; index < materials.Length; index++)
        {
            WriteUInt32(output, unchecked((uint)materials[index].Id));
            WriteUInt32(output, (uint)offsets[index]);
            WriteUInt32(output, (uint)materials[index].Payload.Length);
            WriteName(output, materials[index].Name);
        }
        WriteUInt32(output, 0);
        var result = output.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(4), directory);
        return result;
    }

    /// <summary>Writes one original short Latin-1 name without applying extraction disambiguation.</summary>
    /// <param name="output">The owned fixture destination.</param><param name="name">The original label.</param>
    private static void WriteName(Stream output, string name)
    {
        var bytes = Encoding.Latin1.GetBytes(name);
        output.WriteByte(checked((byte)bytes.Length));
        output.Write(bytes);
    }

    /// <summary>Writes one independent source word.</summary>
    /// <param name="output">The owned destination.</param><param name="value">The exact big-endian word.</param>
    private static void WriteUInt32(Stream output, uint value)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, value);
        output.Write(word);
    }

    /// <summary>Observes real borrowed source ranges without replacing parser or ownership behavior.</summary>
    private sealed class ObservedInput(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        internal List<(long Offset, int Count)> Reads { get; } = [];
        internal Action<long, int>? AfterRead { get; set; }

        /// <summary>Records and optionally cancels after one actual source read.</summary>
        /// <param name="buffer">The caller's bounded destination.</param><returns>The actual number of bytes read.</returns>
        public override int Read(Span<byte> buffer)
        {
            var offset = Position;
            var count = base.Read(buffer);
            Reads.Add((offset, count));
            AfterRead?.Invoke(offset, count);
            return count;
        }
    }
}
