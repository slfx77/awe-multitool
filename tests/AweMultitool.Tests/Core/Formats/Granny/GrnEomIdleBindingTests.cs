// SPDX-License-Identifier: 0BSD
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Requires the measured EOM executable, authored character and same-source companion before choosing an idle.</summary>
public sealed class GrnEomIdleBindingTests(TestPaths paths)
{
    /// <summary>Retained paths preserve an installation prefix but reject aliases and partial directory matches.</summary>
    /// <param name="model">The captured source-relative path.</param><param name="accepted">Expected profile admission.</param>
    [Theory]
    [InlineData("models/people/SB_Model.grn", true)]
    [InlineData("game/models/people/SB_Model.grn", true)]
    [InlineData("game/../models/people/SB_Model.grn", false)]
    [InlineData("othermodels/people/SB_Model.grn", false)]
    [InlineData("models/people/SB_idle1.grn", false)]
    public void EvidencePathsRequireExactSafeModelIdentity(string model, bool accepted)
    {
        Assert.Equal(accepted, GrnEomIdleBinding.TryGetSourceEvidence(model, out var executable, out var scenePath));
        using var scene = Scene([Character()]);
        var binding = GrnEomIdleBinding.MatchSource(model, Digest(), scene, TestContext.Current.CancellationToken);
        if (!accepted)
        {
            Assert.Empty(executable);
            Assert.Empty(scenePath);
            Assert.Null(binding);
            return;
        }
        var prefix = model.StartsWith("game/", StringComparison.Ordinal) ? "game/" : string.Empty;
        Assert.Equal(prefix + "sb2.exe", executable);
        Assert.Equal(prefix + GrnEomIdleBinding.ScenePath, scenePath);
        Assert.NotNull(binding);
        Assert.Equal(prefix + "models/people/SB_idle1.grn", binding.AnimationPath);
        Assert.Equal(GrnEomIdleBinding.Profile, binding.OwnerIdentity);
    }

    /// <summary>Neither another class, changed prefix/layout nor a duplicate can inherit the measured initialization.</summary>
    /// <param name="failure">One independent missing or ambiguous source declaration.</param>
    [Theory]
    [InlineData("class")]
    [InlineData("prefix")]
    [InlineData("version")]
    [InlineData("extent")]
    [InlineData("duplicate")]
    [InlineData("incomplete")]
    public void CharacterEvidenceMustBeCompleteAndUnambiguous(string failure)
    {
        var record = Character(failure == "class" ? "ITEM" : "CHAR", failure == "prefix" ? "patalt" : "sb",
            failure == "version" ? 31 : 32, failure == "extent" ? 528 : 530);
        using var scene = Scene(failure == "duplicate" ? [record, Character()] : [record], failure != "incomplete");
        Assert.Null(GrnEomIdleBinding.MatchSource(GrnEomIdleBinding.ModelPath, Digest(), scene, TestContext.Current.CancellationToken));
    }

    /// <summary>Complete scene membership cannot override a changed engine or a canceled request.</summary>
    [Fact]
    public async Task EngineRevisionAndCancellationRemainIndependentGates()
    {
        using var scene = Scene([Character()]);
        var changed = Digest();
        changed[^1] ^= 1;
        var token = TestContext.Current.CancellationToken;
        Assert.Null(GrnEomIdleBinding.MatchSource(GrnEomIdleBinding.ModelPath, changed, scene, token));
        Assert.Null(GrnEomIdleBinding.MatchSource(GrnEomIdleBinding.ModelPath, [], scene, token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => GrnEomIdleBinding.MatchSource(
            GrnEomIdleBinding.ModelPath, Digest(), scene, canceled.Token));
    }

    /// <summary>The actual opening scene supplies the prefix; explicit animation still bypasses automatic idle selection.</summary>
    [CorpusFact]
    public void OriginalCharacterPreparesIdleWithoutOverridingExplicitSelection()
    {
        var build = paths.Build(AweGame.EmployeeOfTheMonth);
        var model = build?.File(GrnEomIdleBinding.ModelPath);
        var idle = build?.File("models/people/SB_idle1.grn");
        Assert.SkipUnless(model is not null && idle is not null, "The original EOM model and idle are not staged.");
        var token = TestContext.Current.CancellationToken;
        var request = new ModelPreviewRequest(ModelSource.Granny1, model, "SpongeBob");
        var automatic = ModelPreviewBuilder.PrepareThumbnail(request, build!.InstalledDir, token);
        Assert.Equal(GrnEomIdleBinding.Profile, Assert.IsType<ModelIdleBinding>(automatic.IdleBinding).OwnerIdentity);
        Assert.Equal(0, Assert.IsType<ModelThumbnailAnimation>(automatic.Animation).ClipIndex);
        Assert.Single(automatic.Model.SharedScene!.Animations);
        Assert.Null(automatic.UnavailableIdlePath);
        var selected = ModelPreviewBuilder.PrepareThumbnail(request with { AnimationPath = idle }, build.InstalledDir, token);
        Assert.Null(selected.IdleBinding);
        Assert.NotNull(selected.Animation);
        // The loader retains the selected path's spelling; the original directory uses SB_Idle1.grn.
        Assert.Equal("SB_idle1", automatic.Model.SharedScene.Animations[0].Name);
        Assert.Equal(Path.GetFileNameWithoutExtension(idle), selected.Model.SharedScene!.Animations[0].Name);
        Assert.NotEqual(automatic.ContentHash, selected.ContentHash);
    }

    /// <summary>Files uses its original evidence occurrences, refuses duplicate scenes and preserves explicit options.</summary>
    [CorpusFact]
    public async Task RetainedSourceReadsOnlyUniqueLocalEvidenceAndRetiresCursors()
    {
        var build = paths.Build(AweGame.EmployeeOfTheMonth);
        var enginePath = build?.File("sb2.exe");
        var scenePath = build?.File(GrnEomIdleBinding.ScenePath);
        Assert.SkipUnless(enginePath is not null && scenePath is not null, "The original EOM evidence is not staged.");
        var token = TestContext.Current.CancellationToken;
        await using var source = new ArchiveModelTestSource { ForwardOnly = true };
        var model = source.Add("game/models/people", "SB_Model.grn", [1]);
        var engine = source.Add("game", "sb2.exe", await File.ReadAllBytesAsync(enginePath, token));
        var sceneBytes = await File.ReadAllBytesAsync(scenePath, token);
        var scene = source.Add("game/scenes", "c1l0s1.scn", sceneBytes);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var request = new ArchiveModelPreviewRequest(catalog, model.Reference);
        var binding = Assert.IsType<ModelIdleBinding>(await ArchiveModelIdleResolver.ResolveAsync(request, null, token));
        Assert.Equal("game/models/people/SB_idle1.grn", binding.AnimationPath);
        Assert.Collection(source.Opened, item => Assert.Equal(engine.Reference, item), item => Assert.Equal(scene.Reference, item));
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        source.Opened.Clear();
        var explicitRequest = new ArchiveModelPreviewRequest(catalog, model.Reference,
            readerOptions: new Dictionary<string, string> { [GrannyModelSourceOptions.AnimationSourceOption] = "game/models/people/SB_idle1.grn" });
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(explicitRequest, null, token));
        Assert.Empty(source.Opened);
        source.Add("game/scenes", "c1l0s1.scn", sceneBytes);
        Assert.Null(await ArchiveModelIdleResolver.ResolveAsync(
            new(AssetBrowserCatalog.FromArchive(source), model.Reference), null, token));
        Assert.Equal(engine.Reference, Assert.Single(source.Opened));
        Assert.Equal(0, source.ActiveStreams);
    }

    /// <summary>Creates a source-declared character layout independently of the profile's matching implementation.</summary>
    private static SceneRecord Character(string code = "CHAR", string name = "sb", int version = 32, int length = 530)
    {
        var data = new byte[length];
        Encoding.ASCII.GetBytes(name).CopyTo(data, 6);
        return new SceneRecord { Code = code, Version = version, Offset = 0, Length = length, ExtraBlocks = 0, Data = data };
    }

    /// <summary>Retains explicit generation-two completeness without relying on a generation-three terminator.</summary>
    private static SceneDocument Scene(SceneRecord[] records, bool complete = true)
    {
        var length = records.Sum(static record => record.Length);
        return new SceneDocument
        {
            Name = GrnEomIdleBinding.ScenePath,
            SelfPath = string.Empty,
            Generation = SceneGeneration.Generation2,
            Records = records,
            HasTerminator = false,
            Length = length,
            BytesConsumed = complete ? length : length - 1
        };
    }

    /// <summary>Returns the independently retained original engine digest.</summary>
    private static byte[] Digest() => Convert.FromHexString("726d7eac5af42d47fb4737e1178264d01795f638bd20db69c772422df7c85120");
}
