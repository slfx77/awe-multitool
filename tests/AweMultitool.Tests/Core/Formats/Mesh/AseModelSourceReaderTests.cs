// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises the ASE reader through retained in-memory sources without filesystem or image-decoder dependencies.</summary>
public sealed class AseModelSourceReaderTests
{
    private static readonly float[] ThirtyFpsTimes = [0f, 1f];
    private static readonly float[] TwentyFourFpsTimes = [0f, 1.25f];

    /// <summary>Recognition follows the content header, including explicit unsupported revisions, rather than a suffix.</summary>
    [Theory]
    [InlineData("asset.bin", "*3DSMAX_ASCIIEXPORT 200", true, ModelProbeKind.Supported)]
    [InlineData("asset.dat", "\uFEFF \r\n*3DSMAX_ASCIIEXPORT 200\n", true, ModelProbeKind.Supported)]
    [InlineData("asset.ase", "not a model", true, ModelProbeKind.NotAModel)]
    [InlineData("asset.bin", "*3DSMAX_ASCIIEXPORT 201", true, ModelProbeKind.Unsupported)]
    [InlineData("asset.bin", "*3DSMAX_ASCIIEXPORT 200x", true, ModelProbeKind.Unsupported)]
    [InlineData("asset.bin", "*3DSMAX_ASCIIEXPORT 200", false, ModelProbeKind.Unsupported)]
    public void ProbeUsesSignatureAndCompleteRevision(string path, string text, bool complete, ModelProbeKind expected)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var entry = new AssetEntry(new("probe-source", path, "entry-9"), bytes.Length);
        var result = new AseModelSourceReader().Probe(new ModelSourceCandidate(entry, bytes, complete));
        Assert.Equal(expected, result.Kind);
        if (expected != ModelProbeKind.NotAModel)
        {
            Assert.Equal(ModelProbeConfidence.Confirmed, result.Confidence);
            Assert.NotNull(result.Evidence);
        }
        if (expected == ModelProbeKind.Unsupported) Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    /// <summary>Unknown keywords increase the independent denominator and remain native even when they resemble geometry tags.</summary>
    [Fact]
    public async Task CensusCountsUnknownOccurrencesIndependentlyOfParsedMeshes()
    {
        await using var source = new MemorySource();
        var first = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model()), "base");
        var second = source.Add(first.Reference.Path, Encoding.UTF8.GetBytes(Model() + """

            *UNKNOWN_VENDOR {
                *UNKNOWN_FIELD "first value"
                *UNKNOWN_FIELD "second value"
                *MESH_VERTEX 17 8 9 10
            }
            """), "extended");
        var baseline = await ReadAsync(source, first);
        var extended = await ReadAsync(source, second);
        Assert.Equal(baseline.Coverage.TotalCount + 4, extended.Coverage.TotalCount);
        Assert.Equal(baseline.Coverage.TypedCount, extended.Coverage.TypedCount);
        Assert.Equal(0, extended.Coverage.DroppedCount);
        var unknown = extended.Coverage.Elements.Where(element => element.Kind == "*UNKNOWN_FIELD").ToArray();
        Assert.Equal(2, unknown.Length);
        Assert.NotEqual(unknown[0].Identity, unknown[1].Identity);
        Assert.All(unknown, element => Assert.Equal(ModelSourceCoverageKind.NativeOnly,
            extended.Coverage.GetClassification(element.Identity).Kind));
        var values = extended.Document.NativeStates.Where(state => state.Kind == "awt.ase.field")
            .Select(state => JsonNode.Parse(state.PayloadJson)!)
            .Where(node => node["tag"]!.GetValue<string>() == "*UNKNOWN_FIELD")
            .Select(node => node["values"]!.GetValue<string>()).ToArray();
        Assert.Equal(["\"first value\"", "\"second value\""], values);
        Assert.Equal(baseline.Document.Meshes[0].Primitives[0].Vertices,
            extended.Document.Meshes[0].Primitives[0].Vertices);
    }

    /// <summary>The exact authored scene FPS becomes typed clip metadata while its lexical native row and existing key times remain intact.</summary>
    [Fact]
    public async Task AuthoredFrameRateReachesOnlyExistingAnimatedClips()
    {
        await using var source = new MemorySource();
        var animated = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(
            AnimatedModel().Replace("*SCENE_FRAMESPEED 30", "*SCENE_FRAMESPEED 24", StringComparison.Ordinal)), "animated");
        var still = source.Add(animated.Reference.Path, Encoding.UTF8.GetBytes(Model()), "static");
        var result = await ReadAsync(source, animated);
        var clip = Assert.Single(result.Document.Animations);
        var timing = Assert.IsType<SceneAnimationTiming>(clip.Timing);
        Assert.Equal(24, timing.FramesPerSecond);
        Assert.Equal(SceneValueProvenance.Authored, timing.Provenance);
        Assert.Null(timing.RawRate);
        Assert.Null(timing.RawRateUnit);
        Assert.Contains("*SCENE/*SCENE_FRAMESPEED", timing.Evidence!, StringComparison.Ordinal);
        Assert.Null(clip.Clock);
        Assert.All(clip.MorphTracks, track => Assert.Null(track.Clock));
        Assert.Equal(TwentyFourFpsTimes, Assert.Single(clip.MorphTracks).Times);
        var field = Assert.Single(result.Coverage.Elements, element => element.Kind == "*SCENE_FRAMESPEED");
        Assert.Equal(ModelSourceCoverageKind.Typed, result.Coverage.GetClassification(field.Identity).Kind);
        Assert.Contains(field.Identity, timing.Evidence!, StringComparison.Ordinal);
        var raw = Assert.Single(result.Document.NativeStates.Where(state => state.Kind == "awt.ase.field")
            .Select(state => JsonNode.Parse(state.PayloadJson)!),
            row => row["tag"]!.GetValue<string>() == "*SCENE_FRAMESPEED");
        Assert.Equal("24", raw["values"]!.GetValue<string>());
        var staticResult = await ReadAsync(source, still);
        Assert.Empty(staticResult.Document.Animations);
        var staticField = Assert.Single(staticResult.Coverage.Elements, element => element.Kind == "*SCENE_FRAMESPEED");
        Assert.Equal(ModelSourceCoverageKind.NativeOnly, staticResult.Coverage.GetClassification(staticField.Identity).Kind);
    }

    /// <summary>Missing scene FPS stays unknown even when a different block contains a tag with the same spelling.</summary>
    /// <param name="nestedLookalike">Whether an uninterpreted vendor block declares an unrelated matching tag.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParserFallbackAndWrongScopeCannotClaimAuthoredFrameRate(bool nestedLookalike)
    {
        var text = AnimatedModel().Replace("*SCENE_FRAMESPEED 30", "", StringComparison.Ordinal);
        if (nestedLookalike) text += "\n*UNKNOWN_VENDOR { *SCENE_FRAMESPEED 75 }";
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(text));
        var result = await ReadAsync(source, entry);
        var clip = Assert.Single(result.Document.Animations);
        Assert.Null(clip.Timing);
        Assert.Null(clip.Clock);
        Assert.Equal(ThirtyFpsTimes, Assert.Single(clip.MorphTracks).Times);
        foreach (var field in result.Coverage.Elements.Where(element => element.Kind == "*SCENE_FRAMESPEED"))
            Assert.Equal(ModelSourceCoverageKind.NativeOnly, result.Coverage.GetClassification(field.Identity).Kind);
    }

    /// <summary>The registered strict GLB writer publishes authored FPS as explicit metadata without inventing a playback clock or changing source keys.</summary>
    [Fact]
    public async Task StrictModelGlbExportPreservesAuthoredFrameRateMetadata()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(AnimatedModel()));
        var read = await ReadAsync(source, entry, purpose: ModelReadPurpose.Conversion,
            options: new Dictionary<string, string> { [AseModelUnits.OptionName] = "1" });
        var original = Assert.Single(read.Document.Animations);
        var writer = new ModelGlbWriter();
        var environment = await writer.PreflightAsync(new Dictionary<string, string>(), TestContext.Current.CancellationToken);
        var plan = writer.Plan(read.Document, environment, new(), TestContext.Current.CancellationToken);
        Assert.Equal(ModelFidelityOutcome.Metadata, Assert.Single(plan.Fidelity.Rows,
            row => row.FeatureId == "animation/timing").Outcome);
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var output = Path.Combine(directory.Root, "authored-timing.glb");
        var result = await writer.WriteAsync(new(plan, output), TestContext.Current.CancellationToken);
        Assert.Equal(ModelItemOutcome.Converted, result.Outcome);
        var graph = ModelRoot.Load(output);
        Assert.Single(graph.LogicalAnimations);
        var carrier = Assert.Single(JsonNode.Parse(graph.GetJsonPreview())!["extras"]!["multitoolAnimationMetadata"]!["clips"]!.AsArray())!;
        Assert.Equal(0, carrier["sourceAnimation"]!.GetValue<int>());
        Assert.Equal(0, carrier["outputAnimation"]!.GetValue<int>());
        Assert.Equal(30d, carrier["timing"]!["framesPerSecond"]!.GetValue<double>());
        Assert.Equal("Authored", carrier["timing"]!["provenance"]!.GetValue<string>());
        Assert.Equal(original.Timing!.Evidence, carrier["timing"]!["evidence"]!.GetValue<string>());
        Assert.Equal(ThirtyFpsTimes, Assert.Single(original.MorphTracks).Times);
        Assert.Null(original.Clock);
    }

    /// <summary>Hashing uses original bytes, and identical virtual paths retain distinct source occurrence identities.</summary>
    [Fact]
    public async Task KeepsOriginalHashAndExactOccurrenceWithoutReopeningInput()
    {
        await using var source = new MemorySource();
        var firstBytes = Encoding.UTF8.GetBytes("\uFEFF" + Model());
        var first = source.Add("models/__source_reader_synthetic__.bin", firstBytes, "archive-entry-3");
        var second = source.Add(first.Reference.Path, Encoding.UTF8.GetBytes(Model() + "\n*COMMENT \"other\""), "archive-entry-7");
        var result = await ReadAsync(source, first, detail: ModelNativeDetail.Full);
        var other = await ReadAsync(source, second);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(firstBytes)), result.Document.SourceProvenance!.Sha256);
        Assert.Equal(first.Reference.Path, result.Document.SourceProvenance.RelativePath);
        Assert.Equal(first.Reference, result.Coverage.Source);
        Assert.Equal(first.Reference.ToString(), result.Document.SourceIdentity);
        Assert.NotEqual(result.Document.SourceIdentity, other.Document.SourceIdentity);
        var raw = Assert.Single(result.Document.NativeStates, state => state.Kind == "awt.ase.raw");
        Assert.Equal(firstBytes, raw.CopyRawContent());
        Assert.Equal(first.Reference, raw.SourceLocation!.AssetReference);
        Assert.Equal(new[] { first.Reference, second.Reference }, source.Opened.Select(item => item.Reference));
        Assert.False(source.Disposed);
    }

    /// <summary>Reading retains unused and coincident points, duplicate objects and nonunit source normals.</summary>
    [Fact]
    public async Task ReadDoesNotWeldRotateOrDropSourceGeometry()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model() + """

            *GEOMOBJECT { *NODE_NAME "Bip01" }
            *GEOMOBJECT { *NODE_NAME "same" }
            """));
        var result = await ReadAsync(source, entry);
        Assert.Equal(["same", "Bip01", "same"], result.Document.Nodes.Select(node => node.Name));
        Assert.Null(result.Document.Nodes[1].MeshIndex);
        Assert.Null(result.Document.Nodes[2].MeshIndex);
        Assert.All(result.Document.Nodes, node => Assert.Equal(Matrix4x4.Identity, node.LocalTransform));
        var primitive = Assert.Single(Assert.Single(result.Document.Meshes).Primitives);
        Assert.Equal(4, primitive.PointIndices!.PointCount);
        Assert.Equal([0, 1, 2], primitive.PointIndices.Values);
        Assert.Equal(new Vector3(2, 3, 4), primitive.Vertices[0].Position);
        Assert.Equal(new Vector3(0, 3, 0), primitive.Vertices[0].Normal);
        Assert.Equal(4, Assert.Single(primitive.Attributes, attribute => attribute.Name == "ase.points").Count);
        Assert.Equal(Vector3.UnitZ, result.Document.SourceBasis!.Up);
        Assert.False(result.Document.SourceBasis.NormalizedByReader);
    }

    /// <summary>Inspection may keep explicitly unknown units, whereas conversion requires a caller-supplied physical factor.</summary>
    [Fact]
    public async Task InspectionUnitsRemainUnknownAndConversionRequiresExplicitFactor()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model()));
        var inspection = await ReadAsync(source, entry);
        Assert.Equal(SceneValueProvenance.Unknown, inspection.Document.Units!.Provenance);
        Assert.Equal(1, inspection.Document.Units.MetersPerUnit);
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(source, entry, purpose: ModelReadPurpose.Conversion));
        var conversion = await ReadAsync(source, entry, purpose: ModelReadPurpose.Conversion,
            options: new Dictionary<string, string> { [AseModelUnits.OptionName] = "0.0254" });
        Assert.Equal(.0254, conversion.Document.Units!.MetersPerUnit);
        Assert.Equal(SceneValueProvenance.Assumed, conversion.Document.Units.Provenance);
        Assert.Equal(inspection.Document.Meshes[0].Primitives[0].Vertices,
            conversion.Document.Meshes[0].Primitives[0].Vertices);
    }

    /// <summary>Invalid physical-unit options are rejected before a source interpretation can proceed.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1,25")]
    public async Task RejectsInvalidExplicitUnitFactor(string factor)
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model()));
        await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(source, entry,
            options: new Dictionary<string, string> { [AseModelUnits.OptionName] = factor }));
    }

    /// <summary>Full detail adds original file bytes without changing metadata-only typed geometry or source coverage.</summary>
    [Fact]
    public async Task FullDetailAddsOriginalFileWithoutChangingTypedSemantics()
    {
        await using var source = new MemorySource();
        var bytes = Encoding.UTF8.GetBytes(Model());
        var entry = source.Add("models/__source_reader_synthetic__.bin", bytes);
        var metadata = await ReadAsync(source, entry);
        var full = await ReadAsync(source, entry, detail: ModelNativeDetail.Full);
        Assert.DoesNotContain(metadata.Document.NativeStates, state => state.Kind == "awt.ase.raw");
        var raw = Assert.Single(full.Document.NativeStates, state => state.Kind == "awt.ase.raw");
        Assert.True(raw.HasRawContent);
        Assert.Equal(bytes, raw.CopyRawContent());
        Assert.Equal(metadata.Coverage.TotalCount, full.Coverage.TotalCount);
        Assert.Equal(metadata.Document.Meshes[0].Primitives[0].Vertices, full.Document.Meshes[0].Primitives[0].Vertices);
        Assert.Equal(metadata.Document.SourceProvenance!.Sha256, full.Document.SourceProvenance!.Sha256);
    }

    /// <summary>The reader borrows both stream and source; their caller controls disposal after the read returns.</summary>
    [Fact]
    public async Task LeavesBorrowedInputAndSourceOpenOnSuccess()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model()));
        var item = new ModelSourceItem(source, entry);
        await using var input = await item.OpenReadAsync(TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        var result = new AseModelSourceReader().Read(item,
            new ModelReadContext(item, input, cache, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken);
        Assert.NotEmpty(result.Document.Nodes);
        Assert.True(input.CanRead);
        Assert.Equal(0, Assert.Single(source.Opened).Stream.Disposals);
        Assert.False(source.Disposed);
        input.Position = 0;
        Assert.Equal((int)'*', input.ReadByte());
    }

    /// <summary>Malformed input fails instead of becoming zero-filled geometry and does not dispose borrowed resources.</summary>
    [Theory]
    [InlineData("*MESH_VERTEX 0 2 3 4", "*MESH_VERTEX 0 invalid 3 4")]
    [InlineData("*MESH_NUMVERTEX 4", "*MESH_NUMVERTEX 5")]
    [InlineData("*MESH_VERTEXNORMAL 1 0 0 4", "")]
    [InlineData("*3DSMAX_ASCIIEXPORT 200", "*3DSMAX_ASCIIEXPORT 200\n*UNKNOWN {")]
    public async Task MalformedReadLeavesBorrowedResourcesOpen(string before, string after)
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin",
            Encoding.UTF8.GetBytes(Model().Replace(before, after, StringComparison.Ordinal)));
        var item = new ModelSourceItem(source, entry);
        await using var input = await item.OpenReadAsync(TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        Assert.Throws<InvalidDataException>(() => new AseModelSourceReader().Read(item,
            new ModelReadContext(item, input, cache, purpose: ModelReadPurpose.Inspection), TestContext.Current.CancellationToken));
        Assert.True(input.CanRead);
        Assert.Equal(0, Assert.Single(source.Opened).Stream.Disposals);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation during a borrowed read prevents parsing while leaving source and input disposal to the caller.</summary>
    [Fact]
    public async Task MidReadCancellationLeavesBorrowedResourcesOpen()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model()));
        var item = new ModelSourceItem(source, entry);
        await using var input = (TrackedStream)await item.OpenReadAsync(TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        using var cancellation = new CancellationTokenSource();
        input.AfterRead = cancellation.Cancel;
        var exception = Assert.Throws<OperationCanceledException>(() => new AseModelSourceReader().Read(item,
            new ModelReadContext(item, input, cache, purpose: ModelReadPurpose.Inspection), cancellation.Token));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.True(input.CanRead);
        Assert.Equal(0, input.Disposals);
        Assert.False(source.Disposed);
    }

    /// <summary>Absent or ambiguous companions remain explicit source-image results without opening a guessed occurrence.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingAndAmbiguousCompanionsAreExplicit(bool ambiguous)
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model("paint.png")));
        if (ambiguous)
        {
            source.Add("first/paint.png", [1, 2, 3], "first");
            source.Add("second/paint.png", [4, 5, 6], "second");
        }
        var result = await ReadAsync(source, entry);
        var image = Assert.Single(result.Document.Images).Source!;
        Assert.Null(image.Original);
        Assert.Equal(SceneImageOrigin.SourceReference, image.Origin);
        Assert.Contains(ambiguous ? "ambiguous" : "No retained-source companion", image.MissingReason, StringComparison.Ordinal);
        Assert.Single(source.Opened);
        Assert.Equal(0, Assert.Single(result.Document.Materials).Texture!.Value.ImageIndex);
    }

    /// <summary>Inspection retains even undecodable PNG-marked bytes without manufacturing decoded dimensions or legacy pixels.</summary>
    [Fact]
    public async Task EncodedCompanionInspectionDoesNotDecodePixels()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model("paint.png")));
        byte[] junkPng = [137, 80, 78, 71, 13, 10, 26, 10, 99, 98, 97];
        var companion = source.Add("models/paint.png", junkPng, "texture-entry-5");
        var reader = new AseModelSourceReader();
        Assert.True(reader.SupportsInspectionWithoutPixelDecoding);
        var result = await ReadAsync(source, entry);
        var image = Assert.Single(result.Document.Images);
        Assert.Equal(0, image.ByteLength);
        Assert.Equal("png", image.Source!.Container);
        Assert.Equal(junkPng, image.Source.Original!.CopyContent());
        Assert.Equal(companion.Reference, image.Source.Location!.AssetReference);
        Assert.Null(image.Source.Descriptor.Width);
        Assert.Null(image.Source.Descriptor.Height);
        Assert.Equal(SceneTextureChannels.Unknown, image.Source.Descriptor.Channels);
        Assert.Equal(SceneColorSpace.Unknown, image.Source.Descriptor.ColorSpace);
        Assert.Empty(image.Source.Descriptor.MipLevels);
        Assert.Null(image.Source.StandardPayload);
        Assert.Null(image.Source.Derivation);
        Assert.Null(image.Source.MissingReason);
        Assert.Throws<InvalidOperationException>(() => image.CopyContent());
        Assert.Equal(2, source.Opened.Count);
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposals > 0));
        Assert.False(source.Disposed);
        junkPng[8] = 0;
        Assert.Equal(99, image.Source.Original.CopyContent()[8]);
    }

    /// <summary>Artist-machine absolute paths are resolved as retained-source names without opening a filesystem path.</summary>
    [Fact]
    public async Task ArtistPathResolvesOnlyWithinBorrowedSource()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin",
            Encoding.UTF8.GetBytes(Model("Z:\\artist-only\\paint.png")));
        var companion = source.Add("models/paint.png", [1, 2, 3], "retained-companion");
        var result = await ReadAsync(source, entry);
        Assert.Equal(companion.Reference, Assert.Single(result.Document.Images).Source!.Location!.AssetReference);
        Assert.Equal(new[] { entry.Reference, companion.Reference }, source.Opened.Select(item => item.Reference));
    }

    /// <summary>Relative bitmap subdirectories resolve through source identity without treating the path as a bare basename.</summary>
    [Fact]
    public async Task RelativeCompanionPathResolvesInsideBorrowedSource()
    {
        await using var source = new MemorySource();
        var entry = source.Add("models/__source_reader_synthetic__.bin", Encoding.UTF8.GetBytes(Model("textures/paint.png")));
        var companion = source.Add("models/textures/paint.png", [7, 8, 9], "nested-companion");
        var result = await ReadAsync(source, entry);
        Assert.Equal(companion.Reference, Assert.Single(result.Document.Images).Source!.Location!.AssetReference);
    }

    /// <summary>Creates a fresh owned input/cache for one reader call, leaving the retained source borrowed.</summary>
    private static async Task<ModelReadResult> ReadAsync(MemorySource source, AssetEntry entry,
        ModelNativeDetail detail = ModelNativeDetail.Metadata, ModelReadPurpose purpose = ModelReadPurpose.Inspection,
        IReadOnlyDictionary<string, string>? options = null)
    {
        var item = new ModelSourceItem(source, entry);
        await using var input = await item.OpenReadAsync(TestContext.Current.CancellationToken);
        await using var cache = new AseModelReadCache();
        return new AseModelSourceReader().Read(item, new ModelReadContext(item, input, cache, detail, options,
            purpose: purpose), TestContext.Current.CancellationToken);
    }

    /// <summary>Duplicates the complete existing mesh fixture as two ordered source snapshots with one second of authored ticks.</summary>
    /// <returns>A tiny strict ASE containing the same material, UV and normal declarations in both poses.</returns>
    private static string AnimatedModel()
    {
        var text = Model();
        var meshStart = text.IndexOf("*MESH {", StringComparison.Ordinal);
        var objectEnd = text.LastIndexOf('}');
        var mesh = text[meshStart..objectEnd].TrimEnd();
        var next = mesh.Replace("*TIMEVALUE 0", "*TIMEVALUE 4800", StringComparison.Ordinal)
            .Replace("*MESH_VERTEX 0 2 3 4", "*MESH_VERTEX 0 2 3 5", StringComparison.Ordinal);
        return text[..meshStart] + "*MESH_ANIMATION {\n" + mesh + "\n" + next + "\n}\n" + text[objectEnd..];
    }

    /// <summary>Returns a complete tiny strict ASE with unused points/UVs and normal declarations outside ABC order.</summary>
    private static string Model(string? bitmap = null) => """
        *3DSMAX_ASCIIEXPORT 200
        *SCENE {
            *SCENE_FIRSTFRAME 0
            *SCENE_LASTFRAME 30
            *SCENE_FRAMESPEED 30
            *SCENE_TICKSPERFRAME 160
        }
        *MATERIAL_LIST {
            *MATERIAL_COUNT 1
            *MATERIAL 0 {
                *MATERIAL_NAME "plain"
                *MATERIAL_DIFFUSE 1 1 1
        """ + (bitmap is null ? "" : "\n*MAP_DIFFUSE { *BITMAP \"" + bitmap + "\" }\n") + """
            }
        }
        *GEOMOBJECT {
            *NODE_NAME "same"
            *MATERIAL_REF 0
            *MESH {
                *TIMEVALUE 0
                *MESH_NUMVERTEX 4
                *MESH_NUMFACES 1
                *MESH_VERTEX_LIST {
                    *MESH_VERTEX 0 2 3 4
                    *MESH_VERTEX 1 3 3 4
                    *MESH_VERTEX 2 2 4 4
                    *MESH_VERTEX 3 2 3 4
                }
                *MESH_FACE_LIST {
                    *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_MTLID 0
                }
                *MESH_NUMTVERTEX 4
                *MESH_NUMTVFACES 1
                *MESH_TVERTLIST {
                    *MESH_TVERT 0 0.25 0.75 7
                    *MESH_TVERT 1 1 0 0
                    *MESH_TVERT 2 0 1 0
                    *MESH_TVERT 3 1 1 9
                }
                *MESH_TFACELIST { *MESH_TFACE 0 0 1 2 }
                *MESH_NORMALS {
                    *MESH_FACENORMAL 0 0 0 2
                    *MESH_VERTEXNORMAL 2 2 0 0
                    *MESH_VERTEXNORMAL 0 0 3 0
                    *MESH_VERTEXNORMAL 1 0 0 4
                }
            }
        }
        """;

    /// <summary>An exact-occurrence in-memory catalog recording source and stream ownership separately.</summary>
    private sealed class MemorySource : IAssetSource
    {
        private readonly Dictionary<AssetReference, (AssetEntry Entry, byte[] Bytes)> _entries = [];
        public string Id => "ase-source-reader-test";
        public string DisplayName => "ASE reader fixture";
        public StringComparer PathComparer => StringComparer.Ordinal;
        public bool Disposed { get; private set; }
        public List<(AssetReference Reference, TrackedStream Stream)> Opened { get; } = [];

        /// <summary>Registers one borrowed payload under its exact path and optional duplicate occurrence identity.</summary>
        public AssetEntry Add(string path, byte[] bytes, string? occurrence = null)
        {
            var entry = new AssetEntry(new(Id, path, occurrence), bytes.Length);
            _entries.Add(entry.Reference, (entry, bytes));
            return entry;
        }

        /// <summary>Enumerates metadata only, retaining duplicate paths with independent occurrence tokens.</summary>
        public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            await Task.CompletedTask;
            foreach (var value in _entries.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (prefix is null || value.Entry.Reference.Path.StartsWith(prefix, StringComparison.Ordinal))
                    yield return value.Entry;
            }
        }

        /// <summary>Opens only an exact registered occurrence; path fallback cannot hide a reader identity error.</summary>
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            var stream = new TrackedStream(_entries[reference].Bytes);
            Opened.Add((reference, stream));
            return ValueTask.FromResult<Stream>(stream);
        }

        /// <summary>Records source-owner disposal without taking ownership of caller-opened streams.</summary>
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A borrowed-input probe that records disposal and can cancel immediately after an actual read.</summary>
    private sealed class TrackedStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public int Disposals { get; private set; }
        public Action? AfterRead { get; set; }

        /// <summary>Reads real payload bytes, then runs the optional cancellation trigger.</summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            AfterRead?.Invoke();
            return read;
        }

        /// <summary>Records disposal independently from the source's lifetime.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposals++;
            base.Dispose(disposing);
        }
    }
}
