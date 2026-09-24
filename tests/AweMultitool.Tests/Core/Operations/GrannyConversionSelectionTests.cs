// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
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
