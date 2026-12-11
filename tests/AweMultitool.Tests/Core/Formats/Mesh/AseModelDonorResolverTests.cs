// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks retained-source donor matching and provenance without converting or repairing original mesh data.</summary>
public sealed class AseModelDonorResolverTests
{
    /// <summary>The production reader resolves both registered and unclaimed clips without replacing original topology, UVs or animation frames.</summary>
    /// <param name="clipName">A source name inside or outside the recovered engine table.</param>
    /// <param name="donorName">A compatible textured sibling selected by the existing ranking.</param>
    [Theory]
    [InlineData("bennywalk.ASE", "bennystop.ASE")]
    [InlineData("abductwave.ASE", "abductstop.ASE")]
    [InlineData("__unclaimed_clip.ASE", "__unclaimed_surface.ASE")]
    [InlineData("__unclaimed_clip.bin", "__unclaimed_surface.ASE")]
    public async Task ProductionReaderRetainsOriginalGeometryAndExactDonorMetadata(string clipName, string donorName)
    {
        await using var source = new MemorySource();
        var originalBytes = Encoding.UTF8.GetBytes(Text(false, animated: true));
        var owner = source.Add("ase/" + clipName, originalBytes, "clip-entry-3");
        var donorText = Text(true).Replace("A: 0 B: 1 C: 2", "A: 0 B: 1 C: 3", StringComparison.Ordinal);
        var donorBytes = Encoding.UTF8.GetBytes("\uFEFF" + donorText);
        var donor = source.Add("ase/" + donorName, donorBytes, "surface-entry-9");
        var item = new ModelSourceItem(source, owner);
        await using var input = await item.OpenReadAsync(TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        var result = new AseModelSourceReader().Read(item,
            new ModelReadContext(item, input, cache, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);

        var primitive = Assert.Single(Assert.Single(result.Document.Meshes).Primitives);
        Assert.Equal([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], primitive.Vertices.Select(vertex => vertex.Position));
        Assert.Equal([0, 1, 2], primitive.PointIndices!.Values);
        Assert.Equal(4, primitive.PointIndices.PointCount);
        Assert.All(primitive.Vertices, vertex => Assert.Equal(Vector2.Zero, vertex.TexCoord));
        Assert.Equal(2, primitive.MorphTargets.Count);
        Assert.All(primitive.MorphTargets, target =>
            Assert.Equal([Vector3.Zero, Vector3.UnitX, Vector3.UnitY], target.AbsolutePositions));
        Assert.Empty(result.Document.Images);
        Assert.Equal(owner.Reference, result.Coverage.Source);
        Assert.Equal(owner.Reference.ToString(), result.Document.SourceIdentity);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(originalBytes)), result.Document.SourceProvenance!.Sha256);

        var native = Assert.Single(result.Document.NativeStates, state => state.Kind == "awt.ase.donor-surface");
        var metadata = JsonNode.Parse(native.PayloadJson)!;
        Assert.Equal("Resolved", metadata["status"]!.GetValue<string>());
        Assert.Equal(donor.Reference.SourceId, metadata["sourceId"]!.GetValue<string>());
        Assert.Equal(donor.Reference.Path, metadata["path"]!.GetValue<string>());
        Assert.Equal(donor.Reference.OccurrenceId, metadata["occurrence"]!.GetValue<string>());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(donorBytes)), metadata["sha256"]!.GetValue<string>());
        Assert.False(metadata["geometryReconstructed"]!.GetValue<bool>());
        var diagnostic = Assert.Single(result.Document.Diagnostics, row => row.Code == "awt.ase.donor-surface");
        Assert.True(diagnostic.Message.RetainedCharacterCount > 0);
        Assert.Single(result.Document.Diagnostics, row => row.Code == "awt.ase.interpretation-limits");
        Assert.True(input.CanRead);
        Assert.False(source.Disposed);
        Assert.Equal([owner.Reference, donor.Reference], source.Opened.Select(opened => opened.Reference));
        Assert.True(source.Opened[1].Stream.Disposed);
    }

    /// <summary>A selected surface retains original frames and donor byte identity without giving the resolver source ownership.</summary>
    [Fact]
    public async Task SuggestsExactDonorAndLeavesOriginalFramesUnchanged()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/bennywalk.ASE", Text(false, animated: true), "clip-entry-3");
        var donorBytes = Encoding.UTF8.GetBytes("\uFEFF" + Text(true));
        var donor = source.Add("ase/bennystop.ASE", donorBytes, "surface-entry-9");
        var original = Parse(Text(false, animated: true));
        var points = original.Objects[0].Frames[0].Vertices.ToArray();
        var faces = original.Objects[0].Frames[0].Faces.ToArray();
        var result = await ResolveAsync(source, owner, original);
        Assert.Equal(AseModelDonorStatus.Resolved, result.Status);
        Assert.Same(original, result.OriginalScene);
        Assert.Equal(owner.Reference, result.OriginalReference);
        Assert.Equal(donor.Reference, result.DonorReference);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(donorBytes)), result.DonorProvenance!.Sha256);
        Assert.Equal(donor.Reference.Path, result.DonorProvenance.RelativePath);
        Assert.Equal(points, original.Objects[0].Frames[0].Vertices);
        Assert.Equal(faces, original.Objects[0].Frames[0].Faces);
        Assert.Equal(2, original.Objects[0].Frames.Count);
        Assert.Empty(original.Objects[0].Frames[0].TexCoords);
        Assert.NotEmpty(result.DonorScene!.Objects[0].Frames[0].SourceTexCoords);
        Assert.True(Assert.Single(result.Objects).CanAdoptTopology);
        Assert.Equal(.5f, result.Objects[0].OriginalArea);
        Assert.False(source.Disposed);
        Assert.Equal(donor.Reference, Assert.Single(source.Opened).Reference);
        Assert.True(source.Opened[0].Stream.Disposed);
    }

    /// <summary>Exact engine membership outranks a longer but unclaimed filename prefix.</summary>
    [Fact]
    public async Task EngineClassOutranksLongerFilenamePrefix()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/bennywalk.ASE", Text(false));
        var sameClass = source.Add("ase/bennystop.ASE", Text(true));
        source.Add("ase/bennywalkextra.ASE", Text(true));
        var result = await ResolveAsync(source, owner, Parse(Text(false)));
        Assert.Equal(AseModelDonorStatus.Resolved, result.Status);
        Assert.Equal(sameClass.Reference, result.DonorReference);
        Assert.Equal(2, result.Candidates.Count);
    }

    /// <summary>Unclaimed files use the longest shared prefix and preserve the existing filename tie-break.</summary>
    [Fact]
    public async Task PrefixAndFilenameRankingAreDeterministic()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(false));
        source.Add("ase/aaa.ASE", Text(true));
        var winner = source.Add("ase/__fixture_a.ASE", Text(true));
        source.Add("ase/__fixture_z.ASE", Text(true));
        var result = await ResolveAsync(source, owner, Parse(Text(false)));
        Assert.Equal(winner.Reference, result.DonorReference);
    }

    /// <summary>Duplicate case-insensitive sibling names remain ambiguous before any donor payload is selected.</summary>
    [Theory]
    [InlineData("surface.ASE", "surface.ASE")]
    [InlineData("surface.ASE", "SURFACE.ase")]
    public async Task DuplicateNamesOrArchiveOccurrencesAreAmbiguous(string firstName, string secondName)
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(false));
        source.Add("ase/" + firstName, Text(true), "entry-1");
        source.Add("ase/" + secondName, Text(true), "entry-2");
        var result = await ResolveAsync(source, owner, Parse(Text(false)));
        Assert.Equal(AseModelDonorStatus.Ambiguous, result.Status);
        Assert.Null(result.DonorScene);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Different directories or incompatible point counts cannot masquerade as eligible sibling donors.</summary>
    [Fact]
    public async Task MissingExactSignatureDoesNotBroadenToOtherDirectories()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(false));
        source.Add("other/__fixture_stop.ASE", Text(true));
        source.Add("ase/__fixture_different.ASE", Text(true)
            .Replace("*MESH_NUMVERTEX 4", "*MESH_NUMVERTEX 3", StringComparison.Ordinal)
            .Replace("*MESH_VERTEX 3 0 4 0", "", StringComparison.Ordinal));
        var original = Parse(Text(false));
        var result = await ResolveAsync(source, owner, original);
        Assert.Equal(AseModelDonorStatus.Missing, result.Status);
        Assert.Same(original, result.OriginalScene);
        Assert.Null(result.DonorScene);
        Assert.Equal("ase/__fixture_different.ASE", Assert.Single(source.Opened).Reference.Path);
    }

    /// <summary>The established area rule measures candidate faces on original points and rejects stretched topology.</summary>
    [Fact]
    public async Task AreaRuleDoesNotReplaceIncompatibleOriginalTopology()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(false));
        source.Add("ase/__fixture_stop.ASE", Text(true)
            .Replace("A: 0 B: 1 C: 2", "A: 0 B: 1 C: 3", StringComparison.Ordinal));
        var original = Parse(Text(false));
        var result = await ResolveAsync(source, owner, original);
        Assert.Equal(AseModelDonorStatus.Resolved, result.Status);
        var pair = Assert.Single(result.Objects);
        Assert.True(pair.CanBorrowSurface);
        Assert.False(pair.CanAdoptTopology);
        Assert.Equal(.5f, pair.OriginalArea);
        Assert.Equal(2f, pair.DonorAreaOnOriginalPoints);
        Assert.Equal(new AseFace(0, 1, 2, 0), original.Objects[0].Frames[0].Faces[0]);
    }

    /// <summary>Empty and rig-named nodes do not disappear when mesh ordinals are paired between source scenes.</summary>
    [Fact]
    public async Task ObjectMappingRetainsOriginalIndicesAndRigNames()
    {
        await using var source = new MemorySource();
        var originalText = Text(false).Replace("*NODE_NAME \"mesh\"", "*NODE_NAME \"Bip01\"", StringComparison.Ordinal)
            .Replace("*GEOMOBJECT {", "*GEOMOBJECT { *NODE_NAME \"empty\" }\n*GEOMOBJECT {", StringComparison.Ordinal);
        var owner = source.Add("ase/__fixture_walk.ASE", originalText);
        source.Add("ase/__fixture_stop.ASE", Text(true));
        var original = Parse(originalText);
        var result = await ResolveAsync(source, owner, original);
        var pair = Assert.Single(result.Objects);
        Assert.Equal(1, pair.OriginalObjectIndex);
        Assert.Equal(0, pair.DonorObjectIndex);
        Assert.Equal(["empty", "Bip01"], original.Objects.Select(obj => obj.Name));
    }

    /// <summary>Faceless sources are explicit unsupported reconstruction rather than guessed point-count-only matches.</summary>
    [Fact]
    public async Task ZeroFaceInputDoesNotInventTopology()
    {
        await using var source = new MemorySource();
        var original = new AseScene
        {
            Name = "faceless",
            Materials = [],
            Objects = [new AseGeometryObject
            {
                Name = "mesh", Frames = [new AseMeshFrame
                {
                    Vertices = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY], Faces = [], TexCoords = [], TexFaces = [], CornerNormals = []
                }]
            }]
        };
        var owner = source.Add("ase/__fixture_walk.ASE", "*3DSMAX_ASCIIEXPORT 200");
        source.Add("ase/__fixture_stop.ASE", Text(true));
        var result = await ResolveAsync(source, owner, original);
        Assert.Equal(AseModelDonorStatus.Unsupported, result.Status);
        Assert.Same(original, result.OriginalScene);
        Assert.Empty(original.Objects[0].Frames[0].Faces);
        Assert.Empty(source.Opened);
    }

    /// <summary>An original surface bypasses donor enumeration and cannot be silently replaced.</summary>
    [Fact]
    public async Task ExistingSurfaceRequiresNoDonorSearch()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(true));
        var result = await ResolveAsync(source, owner, Parse(Text(true)));
        Assert.Equal(AseModelDonorStatus.NotRequired, result.Status);
        Assert.Equal(0, source.Enumerations);
        Assert.Empty(source.Opened);
    }

    /// <summary>A corrupt admitted candidate fails explicitly and releases its input without disposing the retained source.</summary>
    [Fact]
    public async Task MalformedCandidateDoesNotSelectAReplacement()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(false));
        source.Add("ase/aaa.ASE", Text(true).Replace("*MESH_VERTEX 0 0 0 0", "*MESH_VERTEX 0 bad 0 0", StringComparison.Ordinal));
        source.Add("ase/zzz.ASE", Text(true));
        var original = Parse(Text(false));
        await Assert.ThrowsAsync<InvalidDataException>(() => ResolveAsync(source, owner, original));
        Assert.True(Assert.Single(source.Opened).Stream.Disposed);
        Assert.False(source.Disposed);
        Assert.Empty(original.Objects[0].Frames[0].TexCoords);
    }

    [Fact]
    public async Task PreviewSkipsMalformedOptionalSiblingAndKeepsTheOriginalFrames()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/carltalk.ASE", Text(false));
        var badDonor = source.Add("ase/carlstop.ASE",
            Text(true).Replace("*MESH_VERTEX 0 0 0 0", "*MESH_VERTEX 0 bad 0 0", StringComparison.Ordinal));
        var usableDonor = source.Add("ase/carlwalk.ASE", Text(true));
        var original = Parse(Text(false));

        var result = await ResolveAsync(source, owner, original, ModelReadPurpose.Preview);

        Assert.Equal(AseModelDonorStatus.Resolved, result.Status);
        Assert.Equal(usableDonor.Reference, result.DonorReference);
        Assert.Equal(badDonor.Reference, Assert.Single(result.MalformedPreviewDonors));
        Assert.Same(original, result.OriginalScene);
        Assert.All(source.Opened, opened => Assert.True(opened.Stream.Disposed));
    }

    /// <summary>Pre-cancellation prevents donor enumeration and leaves the borrowed owner input open.</summary>
    [Fact]
    public async Task CancellationDoesNotAcquireSourceOwnership()
    {
        await using var source = new MemorySource();
        var owner = source.Add("ase/__fixture_walk.ASE", Text(false));
        using var input = new MemoryStream([0]);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(new(source, owner), input, cache, purpose: ModelReadPurpose.Inspection);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var original = Parse(Text(false));
        await Assert.ThrowsAsync<OperationCanceledException>(() => AseModelDonorResolver.ResolveAsync(
            original, context, cancellation.Token).AsTask());
        Assert.True(input.CanRead);
        Assert.Equal(0, source.Enumerations);
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Builds a borrowed context without opening or rereading the original input during donor discovery.</summary>
    private static async Task<AseModelDonorResolution> ResolveAsync(MemorySource source, AssetEntry owner, AseScene original,
        ModelReadPurpose purpose = ModelReadPurpose.Inspection)
    {
        using var input = new MemoryStream([0]);
        await using var cache = new AseModelReadCache();
        var result = await AseModelDonorResolver.ResolveAsync(original,
            new ModelReadContext(new(source, owner), input, cache, purpose: purpose), TestContext.Current.CancellationToken);
        Assert.True(input.CanRead);
        Assert.Equal(0, input.Position);
        return result;
    }

    /// <summary>Parses an original fixture using the same strict parser entry point as the source reader.</summary>
    private static AseScene Parse(string text) => AseParser.ParseStrict(text,
        cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Creates one mesh with a deliberately unused point that exposes stretched donor triangles.</summary>
    private static string Text(bool textured, bool animated = false) => "*3DSMAX_ASCIIEXPORT 200\n*GEOMOBJECT {\n*NODE_NAME \"mesh\"\n" +
        Mesh(textured, 0) + (animated ? Mesh(textured, 4800) : "") + "\n}";

    /// <summary>Creates a complete indexed triangle snapshot, with optional source UVs and no implied material.</summary>
    private static string Mesh(bool textured, int ticks) => "*MESH {\n*TIMEVALUE " + ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + """
        *MESH_NUMVERTEX 4
        *MESH_NUMFACES 1
        *MESH_VERTEX_LIST {
            *MESH_VERTEX 0 0 0 0
            *MESH_VERTEX 1 1 0 0
            *MESH_VERTEX 2 0 1 0
            *MESH_VERTEX 3 0 4 0
        }
        *MESH_FACE_LIST { *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_MTLID 0 }
        """ + (textured ? """

        *MESH_NUMTVERTEX 3
        *MESH_NUMTVFACES 1
        *MESH_TVERTLIST {
            *MESH_TVERT 0 0 0 0
            *MESH_TVERT 1 1 0 0
            *MESH_TVERT 2 0 1 0
        }
        *MESH_TFACELIST { *MESH_TFACE 0 0 1 2 }
        """ : "") + "\n}\n";

    /// <summary>An occurrence-aware source recording catalog access and every donor stream's lifetime.</summary>
    private sealed class MemorySource : IAssetSource
    {
        private readonly Dictionary<AssetReference, (AssetEntry Entry, byte[] Bytes)> _entries = [];
        public string Id => "donor-fixture";
        public string DisplayName => "Donor fixture";
        public StringComparer PathComparer => StringComparer.Ordinal;
        public bool Disposed { get; private set; }
        public int Enumerations { get; private set; }
        public List<(AssetReference Reference, TrackedStream Stream)> Opened { get; } = [];

        /// <summary>Registers a source string without giving the resolver filesystem authority.</summary>
        public AssetEntry Add(string path, string text, string? occurrence = null) => Add(path, Encoding.UTF8.GetBytes(text), occurrence);

        /// <summary>Registers exact bytes and duplicate occurrence tokens under their original virtual paths.</summary>
        public AssetEntry Add(string path, byte[] bytes, string? occurrence = null)
        {
            var entry = new AssetEntry(new(Id, path, occurrence), bytes.Length);
            _entries.Add(entry.Reference, (entry, bytes));
            return entry;
        }

        /// <summary>Enumerates catalog metadata and checks the caller's cancellation without reading payloads.</summary>
        public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            Enumerations++;
            await Task.CompletedTask;
            foreach (var item in _entries.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (prefix is null || item.Entry.Reference.Path.StartsWith(prefix, StringComparison.Ordinal)) yield return item.Entry;
            }
        }

        /// <summary>Opens an exact registered donor occurrence and records its independently owned stream.</summary>
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            var stream = new TrackedStream(_entries[reference].Bytes);
            Opened.Add((reference, stream));
            return ValueTask.FromResult<Stream>(stream);
        }

        /// <summary>Records source-owner disposal separately from every opened donor stream.</summary>
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    /// <summary>Records whether an opened donor stream was retired independently of source ownership.</summary>
    private sealed class TrackedStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public bool Disposed { get; private set; }

        /// <summary>Records retirement and then releases the borrowed byte stream.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed = true;
            base.Dispose(disposing);
        }
    }
}
