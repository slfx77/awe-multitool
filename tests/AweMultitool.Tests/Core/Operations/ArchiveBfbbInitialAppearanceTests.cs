// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises source-qualified BFBB appearance, independent role choices and failures through the real retained thumbnail operation.</summary>
public sealed class ArchiveBfbbInitialAppearanceTests(TestPaths paths)
{
    private const string DirectoryPath = "Models/People/sb/";
    private const string BodyPath = DirectoryPath + "SB_Model.GR2";
    private const string IdlePath = DirectoryPath + "SB_Idle1.GR2";
    private const string OutfitPath = DirectoryPath + "outfit1_Model.GR2";

    /// <summary>Source defaults produce a complete dressed actor; selecting rest affects only its animation.</summary>
    /// <param name="rest">Whether the caller explicitly selects rest instead of the registered idle.</param>
    [CorpusTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultsAndExplicitRestRetainCompleteAppearance(bool rest)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = await OriginalsAsync(token);
        await using var source = new ArchiveModelTestSource();
        var entries = Add(source, bytes);
        var lifetime = new ModelReadLifetime();
        var physicalRoot = Path.Combine(Path.GetTempPath(), "awt-selection-root");
        var selection = new ModelPreviewRequest(ModelSource.Granny2, Path.Combine(physicalRoot, BodyPath), "SB_Model",
            ExplicitBindPose: rest);
        var options = GrannyConversionSelection.CapturePhysicalSelection(physicalRoot, selection);
        var result = await PrepareAsync(source, entries[BodyPath], lifetime, options, token);

        var scene = CompleteActor(result);
        Assert.Equal(OutfitPath, result.InitialAppearanceBinding?.InitialOutfitPath);
        Assert.Contains(entries[OutfitPath], source.Opened);
        if (rest)
        {
            Assert.Empty(scene.Animations);
            Assert.Null(result.Animation);
            Assert.Null(result.IdleBinding);
            Assert.DoesNotContain(entries[IdlePath], source.Opened);
        }
        else
        {
            Assert.Single(scene.Animations);
            Assert.NotNull(result.Animation);
            Assert.NotNull(result.IdleBinding);
            Assert.Equal("SB_Idle1.GR2", ModelDetailsPresentation.AnimationLabel(scene, 0));
        }
        Assert.Null(result.UnavailableIdlePath);
        Assert.NotNull(result.ContentHash);
        Retired(source, lifetime);

        // Source conversion captures exactly the admitted appearance; its raw-source option snapshot stays untouched.
        var conversionOptions = GrannyConversionSelection.CapturePreparedAppearance(options, result);
        Assert.Equal(rest ? "false" : null, options.GetValueOrDefault(GrannyModelSourceOptions.OwnAnimationOption));
        Assert.False(options.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption));
        Assert.False(options.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption));
        var conversionLifetime = new ModelReadLifetime();
        var converted = await PrepareAsync(source, entries[BodyPath], conversionLifetime, conversionOptions, token);
        Assert.Equal(scene.Animations.Count, CompleteActor(converted).Animations.Count);
        Assert.Equal("./" + OutfitPath, conversionOptions[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Equal(rest ? null : "./" + IdlePath, conversionOptions.GetValueOrDefault(GrannyModelSourceOptions.AnimationSourceOption));
        Retired(source, conversionLifetime);
    }

    /// <summary>Failure of an automatic clip still produces the authored outfit in rest, with all admitted handles retired.</summary>
    /// <param name="failure">The absent, malformed, ambiguous or unreadable automatic clip.</param>
    [CorpusTheory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("ambiguous")]
    [InlineData("read")]
    public async Task AutomaticIdleFailureRetainsDressedRest(string failure)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = await OriginalsAsync(token);
        if (failure == "missing") bytes.Remove(IdlePath);
        if (failure == "malformed") bytes[IdlePath] = [0xff];
        await using var source = new ArchiveModelTestSource();
        var entries = Add(source, bytes);
        if (failure == "ambiguous") source.Add(DirectoryPath, "SB_Idle1.GR2", bytes[IdlePath]);
        if (failure == "read")
            source.WrapRead = (reference, input) => reference == entries[IdlePath]
                ? new ArchiveBfbbPreviewStream(input, 0, new IOException("automatic idle unavailable")) : input;
        var lifetime = new ModelReadLifetime();

        var result = await PrepareAsync(source, entries[BodyPath], lifetime, null, token);

        Assert.Empty(CompleteActor(result).Animations);
        Assert.Null(result.Animation);
        Assert.Null(result.IdleBinding);
        Assert.Equal(IdlePath, result.UnavailableIdlePath);
        Assert.Equal(OutfitPath, result.InitialAppearanceBinding?.InitialOutfitPath);
        Assert.Contains(entries[OutfitPath], source.Opened);
        Retired(source, lifetime);
    }

    /// <summary>A required outfit or altered qualified body cannot be silently replaced by incomplete actor artwork.</summary>
    /// <param name="failure">The required-source failure to exercise.</param>
    [CorpusTheory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("ambiguous")]
    [InlineData("changed-body")]
    public async Task RequiredAppearanceFailureDoesNotPublishBodyOnly(string failure)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = await OriginalsAsync(token);
        if (failure == "missing") bytes.Remove(OutfitPath);
        if (failure == "malformed") bytes[OutfitPath] = [0xff];
        if (failure == "changed-body") bytes[BodyPath][^1] ^= 1;
        await using var source = new ArchiveModelTestSource();
        var entries = Add(source, bytes);
        if (failure == "ambiguous") source.Add(DirectoryPath, "outfit1_Model.GR2", bytes[OutfitPath]);
        var lifetime = new ModelReadLifetime();

        var error = await Record.ExceptionAsync(() => PrepareAsync(source, entries[BodyPath], lifetime, null, token));

        Assert.True(error is InvalidDataException or NotSupportedException or IOException,
            $"Required appearance must fail before publication; received {error?.GetType().Name ?? "success"}.");
        Retired(source, lifetime);
    }

    /// <summary>Explicit animation and outfit choices each replace only their own automatic role.</summary>
    /// <param name="clip">Whether animation is explicitly selected.</param>
    /// <param name="outfit">Whether outfit is explicitly selected.</param>
    [CorpusTheory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ExplicitRoleChoicesAreIndependent(bool clip, bool outfit)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = await OriginalsAsync(token);
        var selectedClip = bytes[IdlePath];
        var selectedOutfit = bytes[OutfitPath];
        if (clip) bytes[IdlePath] = [0xff];
        if (outfit) bytes[OutfitPath] = [0xff];
        await using var source = new ArchiveModelTestSource();
        var entries = Add(source, bytes);
        var clipEntry = source.Add(DirectoryPath, "selected.GR2", selectedClip);
        var outfitEntry = source.Add(DirectoryPath, "selected-outfit.GR2", selectedOutfit);
        var options = new Dictionary<string, string>();
        if (clip) options[GrannyModelSourceOptions.AnimationSourceOption] = "./" + DirectoryPath + "selected.GR2";
        if (outfit) options[GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./" + DirectoryPath + "selected-outfit.GR2";
        var lifetime = new ModelReadLifetime();

        var result = await PrepareAsync(source, entries[BodyPath], lifetime, options, token);

        Assert.Single(CompleteActor(result).Animations);
        Assert.NotNull(result.Animation);
        Assert.Null(result.UnavailableIdlePath);
        if (clip)
        {
            Assert.Null(result.IdleBinding);
            Assert.Contains(clipEntry.Reference, source.Opened);
            Assert.DoesNotContain(entries[IdlePath], source.Opened);
        }
        else Assert.NotNull(result.IdleBinding);
        if (outfit)
        {
            Assert.Contains(outfitEntry.Reference, source.Opened);
            Assert.DoesNotContain(entries[OutfitPath], source.Opened);
        }
        else Assert.Contains(entries[OutfitPath], source.Opened);
        Retired(source, lifetime);
    }

    /// <summary>A broken explicit clip cannot be silently treated as an unavailable automatic idle.</summary>
    [CorpusFact]
    public async Task ExplicitClipFailureRemainsFatal()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var entries = Add(source, await OriginalsAsync(token));
        var lifetime = new ModelReadLifetime();
        var options = new Dictionary<string, string> { [GrannyModelSourceOptions.AnimationSourceOption] = "./missing.GR2" };

        await Assert.ThrowsAsync<InvalidDataException>(() => PrepareAsync(source, entries[BodyPath], lifetime, options, token));

        Assert.DoesNotContain(entries[IdlePath], source.Opened);
        Retired(source, lifetime);
    }

    /// <summary>Fallback cannot swallow failed retirement of either automatic-clip cursor or lose its retry owner.</summary>
    /// <param name="header">Whether failure occurs during header preflight or during the admitted clip read.</param>
    [CorpusTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticIdleCleanupFailureRemainsRetryable(bool header)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource();
        var entries = Add(source, await OriginalsAsync(token));
        var lifetime = new ModelReadLifetime();
        ArchiveBfbbPreviewStream? child = null;
        var opens = 0;
        source.WrapRead = (reference, input) => reference == entries[IdlePath] && ++opens == (header ? 1 : 2)
            ? child = new ArchiveBfbbPreviewStream(input, 2, new IOException("idle read failed")) : input;
        try
        {
            var error = await Record.ExceptionAsync(() => PrepareAsync(source, entries[BodyPath], lifetime, null, token));
            Assert.NotNull(error);
            Assert.NotNull(child);
            Assert.NotNull(lifetime.UnretiredCache);
            Assert.Equal(1, source.ActiveStreams);
            Assert.False(source.Disposed);
            await lifetime.RetireAsync();
            Assert.Equal(2, child.DisposalAttempts);
            Assert.Equal(1, source.ActiveStreams);
            Assert.NotNull(lifetime.UnretiredCache);
            await lifetime.RetireAsync();
            Assert.Equal(3, child.DisposalAttempts);
            Retired(source, lifetime);
        }
        finally { await lifetime.RetireAsync(); }
    }

    /// <summary>Loads only the seven bounded original files needed by these cases; no corpus payload is copied to disk.</summary>
    private async Task<Dictionary<string, byte[]>> OriginalsAsync(CancellationToken token)
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipUnless(build is not null, "The measured BFBB installation is not staged.");
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var relative in new[] { "sb3.exe", "Scenes/bbmga01.scn3", BodyPath, IdlePath, OutfitPath,
                     DirectoryPath + "SB_Model.omt", DirectoryPath + "outfit1_Model.omt" })
        {
            var path = build.File(relative);
            Assert.SkipUnless(path is not null, "A measured BFBB appearance source is unavailable.");
            bytes.Add(relative, await File.ReadAllBytesAsync(path, token));
        }
        return bytes;
    }

    /// <summary>Places original bytes behind opaque retained-source identities without materializing temporary files.</summary>
    private static Dictionary<string, AssetReference> Add(ArchiveModelTestSource source, Dictionary<string, byte[]> bytes) =>
        bytes.ToDictionary(pair => pair.Key, pair => source.Add(Path.GetDirectoryName(pair.Key)!.Replace('\\', '/'),
            Path.GetFileName(pair.Key), pair.Value).Reference, StringComparer.Ordinal);

    /// <summary>Invokes production appearance preparation with a deterministic admission sample and a caller-owned lifetime.</summary>
    private static Task<ModelThumbnailPreparation> PrepareAsync(ArchiveModelTestSource source, AssetReference body,
        ModelReadLifetime lifetime, IReadOnlyDictionary<string, string>? options, CancellationToken token) =>
        new ArchiveModelThumbnailOperation(new ModelMemoryGate(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024)))
            .ExecuteAsync(new(AssetBrowserCatalog.FromArchive(source), body, readerOptions: options, readLifetime: lifetime), token);

    /// <summary>Checks actual composed geometry and source placement identity rather than only an appearance label.</summary>
    private static ModelDocument CompleteActor(ModelThumbnailPreparation result)
    {
        var scene = Assert.IsType<ModelDocument>(result.Model.SharedScene);
        Assert.Equal("awt.bfbb.appearance", scene.SourceFormat);
        using var metadata = JsonDocument.Parse(scene.ExtrasJson!);
        var placements = metadata.RootElement.GetProperty("multitoolComposition").GetProperty("placements");
        foreach (var identity in new[] { "base", "outfit" })
        {
            var placement = Assert.Single(placements.EnumerateArray(), item => item.GetProperty("identity").GetString() == identity);
            var meshes = placement.GetProperty("ranges").GetProperty("meshes");
            Assert.True(meshes[1].GetInt32() > 0);
            var primitives = scene.Meshes.Skip(meshes[0].GetInt32()).Take(meshes[1].GetInt32())
                .SelectMany(mesh => mesh.Primitives);
            Assert.Contains(primitives, primitive => primitive.Vertices.Count > 0 && primitive.Indices.Count >= 3);
        }
        Assert.True(scene.Skins.Count > 1);
        return scene;
    }

    /// <summary>Successful preparation and ordinary failures retire read resources while borrowing the source owner.</summary>
    private static void Retired(ArchiveModelTestSource source, ModelReadLifetime lifetime)
    {
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
    }
}
