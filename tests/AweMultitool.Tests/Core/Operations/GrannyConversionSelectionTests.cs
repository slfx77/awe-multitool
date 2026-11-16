// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks selection snapshots used before a native destination picker without opening a window or decoder.</summary>
public sealed class GrannyConversionSelectionTests
{
    /// <summary>Omitted choices differ from an explicit bind-pose choice, and callers cannot mutate a captured selection.</summary>
    [Fact]
    public void ChoicesRemainExplicitAndImmutable()
    {
        var omitted = GrannyConversionSelection.CaptureOptions(null, null, null);
        var bindPose = GrannyConversionSelection.CaptureOptions(false, null, null);
        var own = GrannyConversionSelection.CaptureOptions(true, null, null);
        Assert.Empty(omitted);
        Assert.Equal("false", Assert.Single(bindPose).Value);
        Assert.Equal("true", Assert.Single(own).Value);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, string>)own)[GrannyModelSourceOptions.OwnAnimationOption] = "false");
    }

    /// <summary>The same immutable row choice produces distinct source-default, bind, own and selected-clip options.</summary>
    /// <param name="choice">The actual chooser state to capture.</param>
    [Theory]
    [InlineData("default")]
    [InlineData("bind")]
    [InlineData("own")]
    [InlineData("clip")]
    public void PreviewChoicesRetainAnimationIntent(string choice)
    {
        var root = Path.Combine(Path.GetTempPath(), "awt-selection-root");
        var request = new ModelPreviewRequest(ModelSource.Granny2, Path.Combine(root, "body.gr2"), "body",
            AnimateOwnAnimation: choice == "own", ExplicitBindPose: choice == "bind",
            AnimationPath: choice == "clip" ? Path.Combine(root, "idle.gr2") : null);
        var options = GrannyConversionSelection.CapturePhysicalSelection(root, request);
        var expectedOwn = choice switch { "own" => "true", "bind" => "false", _ => null };
        Assert.Equal(expectedOwn, options.GetValueOrDefault(GrannyModelSourceOptions.OwnAnimationOption));
        Assert.Equal(choice == "clip" ? "./idle.gr2" : null,
            options.GetValueOrDefault(GrannyModelSourceOptions.AnimationSourceOption));
        Assert.NotEqual(request with { ExplicitBindPose = false }, request with { ExplicitBindPose = true });
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, string>)options)[GrannyModelSourceOptions.OwnAnimationOption] = "false");
    }

    /// <summary>Conflicting animation intent fails before opening an input in either preparation route.</summary>
    /// <param name="own">Whether bind pose conflicts with own-file or external animation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitBindRejectsConflictingClip(bool own)
    {
        var root = Path.Combine(Path.GetTempPath(), "awt-selection-root");
        var request = new ModelPreviewRequest(ModelSource.Granny2, Path.Combine(root, "missing.gr2"), "body",
            AnimateOwnAnimation: own, AnimationPath: own ? null : Path.Combine(root, "idle.gr2"), ExplicitBindPose: true);
        Assert.Throws<ArgumentException>(() => GrannyConversionSelection.CapturePhysicalSelection(root, request));
        Assert.Throws<ArgumentException>(() => ModelPreviewBuilder.Prepare(request));
    }

    /// <summary>Conversions retain the admitted default or its actual bind fallback without mutating raw-source choices.</summary>
    /// <param name="idleAvailable">Whether preparation actually admitted its registered optional idle.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparedDefaultsAreAnImmutableConversionSnapshot(bool idleAvailable)
    {
        var explicitOptions = GrannyConversionSelection.CaptureOptions(null, null, null);
        var binding = new ModelIdleBinding("models/idle.gr2", "fixture", "proof", DocumentText.Raw("idle"))
        {
            InitialOutfitPath = "models/outfit.gr2"
        };
        var prepared = new ModelThumbnailPreparation(new ModelPreviewPreparation(null, 1), null,
            IdleBinding: idleAvailable ? binding : null)
        { InitialAppearanceBinding = binding };
        var captured = GrannyConversionSelection.CapturePreparedAppearance(explicitOptions, prepared);
        Assert.Empty(explicitOptions);
        Assert.Equal(idleAvailable ? "./models/idle.gr2" : null,
            captured.GetValueOrDefault(GrannyModelSourceOptions.AnimationSourceOption));
        Assert.Equal(idleAvailable ? null : "false",
            captured.GetValueOrDefault(GrannyModelSourceOptions.OwnAnimationOption));
        Assert.Equal("./models/outfit.gr2", captured[GrannyModelSourceOptions.BfbbOutfitSourceOption]);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, string>)captured)[GrannyModelSourceOptions.AnimationSourceOption] = "./later.gr2");
    }

    /// <summary>Explicit roles are never replaced by source defaults when conversion captures a completed preview.</summary>
    /// <param name="choice">The explicit animation selector to preserve.</param>
    [Theory]
    [InlineData("bind")]
    [InlineData("own")]
    [InlineData("clip")]
    [InlineData("occurrence")]
    public void PreparedDefaultsDoNotOverrideExplicitRoles(string choice)
    {
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.BfbbOutfitSourceOption] = "./chosen.gr2",
            [GrannyModelSourceOptions.BfbbOutfitOccurrenceOption] = "outfit-7"
        };
        if (choice is "bind" or "own")
        {
            options.Add(GrannyModelSourceOptions.OwnAnimationOption, choice == "own" ? "true" : "false");
        }
        else
        {
            options.Add(choice == "clip" ? GrannyModelSourceOptions.AnimationSourceOption :
                GrannyModelSourceOptions.AnimationOccurrenceOption, choice == "clip" ? "./chosen-idle.gr2" : "clip-7");
        }
        var binding = new ModelIdleBinding("default-idle.gr2", "fixture", "proof", DocumentText.Raw("idle"))
        {
            InitialOutfitPath = "default-outfit.gr2"
        };
        var prepared = new ModelThumbnailPreparation(new ModelPreviewPreparation(null, 1), null, IdleBinding: binding)
        {
            InitialAppearanceBinding = binding
        };
        var captured = GrannyConversionSelection.CapturePreparedAppearance(options, prepared);
        Assert.Equal(options.OrderBy(pair => pair.Key), captured.OrderBy(pair => pair.Key));
        options.Clear();
        Assert.Equal(3, captured.Count);
    }

    /// <summary>Physical clips are encoded as exact source-root paths, including a root clip with the same basename as a sibling.</summary>
    [Fact]
    public void PhysicalSelectionRetainsExactRootIdentity()
    {
        var root = Path.Combine(Path.GetTempPath(), "awt-selection-root");
        var rootClip = GrannyConversionSelection.CapturePhysicalSelection(root, false, Path.Combine(root, "idle.grn"));
        var nestedClip = GrannyConversionSelection.CapturePhysicalSelection(root, false, Path.Combine(root, "models", "idle.grn"));
        Assert.Equal("./idle.grn", rootClip[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("./models/idle.grn", nestedClip[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("false", rootClip[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.False(rootClip.ContainsKey(GrannyModelSourceOptions.AnimationOccurrenceOption));
    }

    /// <summary>A later animation choice cannot mutate a request captured before the destination picker yields.</summary>
    /// <returns>Completion after request metadata has been captured and the retained source has retired.</returns>
    [Fact]
    public async Task ConversionRequestKeepsCapturedAnimationAndSource()
    {
        using var fixture = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(fixture.Root);
        var model = Path.Combine(fixture.Root, "model.gr2");
        await File.WriteAllTextAsync(model, "metadata-only request fixture", token);
        await using var source = new FolderAssetSource(fixture.Root);
        var input = ModelWorkflow.CreateFileInput(source, fixture.Root, model);
        var selectedAnimation = Path.Combine(fixture.Root, "clips", "idle.gr2");
        var captured = GrannyConversionSelection.CapturePhysicalSelection(fixture.Root, false, selectedAnimation);
        var request = ModelWorkflow.CreateConversionRequest([input], Path.Combine(fixture.Root, "output"),
            new ModelConvertOptions("blend", scale: 2), 0.01, null, captured, token);
        selectedAnimation = Path.Combine(fixture.Root, "clips", "run.gr2");
        var replacement = GrannyConversionSelection.CapturePhysicalSelection(fixture.Root, false, selectedAnimation);

        Assert.Same(source, Assert.Single(request.Output.Inputs).Source.Source);
        Assert.Equal("./clips/idle.gr2", request.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("./clips/run.gr2", replacement[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("false", request.AppOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("0.01", request.AppOptions[AseModelUnits.OptionName]);
        Assert.Equal("blend", request.Output.Options.Format);
        Assert.Equal(2, request.Output.Options.Scale);
    }

    /// <summary>A source-relative name and exact archive occurrence are passed unchanged for reader-owned resolution.</summary>
    [Fact]
    public void OccurrenceSelectionDoesNotLoseIdentity()
    {
        var options = GrannyConversionSelection.CaptureOptions(false, "./clips/idle.gr2", "occurrence-17");
        Assert.Equal("./clips/idle.gr2", options[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("occurrence-17", options[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Equal("false", options[GrannyModelSourceOptions.OwnAnimationOption]);
    }

    /// <summary>Folder prefix similarity and parent traversal cannot expand a captured source lease.</summary>
    [Fact]
    public void PhysicalSelectionRejectsEscapedPathsAndConflictingClips()
    {
        var root = Path.Combine(Path.GetTempPath(), "awt-selection-root");
        Assert.Throws<ArgumentException>(() => GrannyConversionSelection.CapturePhysicalSelection(root, false,
            Path.Combine(root + "-other", "idle.grn")));
        Assert.Throws<ArgumentException>(() => GrannyConversionSelection.CapturePhysicalSelection(root, false,
            Path.Combine(root, "..", "idle.grn")));
        Assert.Throws<ArgumentException>(() => GrannyConversionSelection.CapturePhysicalSelection(root, false, root));
        Assert.Throws<ArgumentException>(() => GrannyConversionSelection.CapturePhysicalSelection(root, true,
            Path.Combine(root, "idle.grn")));
    }
}
