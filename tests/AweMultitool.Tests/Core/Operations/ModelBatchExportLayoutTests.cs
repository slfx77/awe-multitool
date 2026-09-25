using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks output collisions introduced by recursive model selection without creating payloads or files.</summary>
public sealed class ModelBatchExportLayoutTests
{
    /// <summary>A generated shape name and an authored loose filename never resolve to the same GLB.</summary>
    [Fact]
    public void EmbeddedAndLooseNamesReserveTogether()
    {
        using var directory = new ModelExportTestDirectory();
        var output = Path.Combine(directory.Root, "out");
        var shape = new ModelPreviewRequest(ModelSource.Shape, Path.Combine(directory.Root, "scene.omt"),
            "object", 7, OmtDirectoryOrdinal: 2);
        var loose = new ModelPreviewRequest(ModelSource.Granny1, Path.Combine(directory.Root, "scene.shape-2.grn"), "object");

        var targets = ModelBatchExportLayout.Plan([shape, loose], directory.Root, output);

        Assert.Same(shape, targets[0].Source);
        Assert.Same(loose, targets[1].Source);
        Assert.Equal(2, targets.Select(target => target.TargetPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(targets, target => Assert.Equal(output, Path.GetDirectoryName(target.TargetPath)));
        Assert.Equal(targets.Select(target => target.TargetPath),
            ModelBatchExportLayout.Plan([shape, loose], directory.Root, output).Select(target => target.TargetPath));
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Duplicate names and chunk IDs retain their distinct original directory ordinals and nested paths.</summary>
    [Fact]
    public void EmbeddedOccurrencesRetainOrdinalsInsteadOfDisplayNames()
    {
        using var directory = new ModelExportTestDirectory();
        var output = Path.Combine(directory.Root, "out");
        var source = Path.Combine(directory.Root, "nested", "scene.omt");
        var first = new ModelPreviewRequest(ModelSource.Shape, source, "same", 7, OmtDirectoryOrdinal: 2);
        var second = first with { OmtDirectoryOrdinal = 8 };

        var targets = ModelBatchExportLayout.Plan([first, second], directory.Root, output);

        Assert.Equal(Path.Combine(output, "nested", "scene.shape-2.glb"), targets[0].TargetPath);
        Assert.Equal(Path.Combine(output, "nested", "scene.shape-8.glb"), targets[1].TargetPath);
        Assert.Same(first, targets[0].Source);
        Assert.Same(second, targets[1].Source);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>All standalone output identities match the established batch planner, including same-stem format conflicts.</summary>
    [Fact]
    public void StandaloneDestinationsPreserveExistingConvention()
    {
        using var directory = new ModelExportTestDirectory();
        var output = Path.Combine(directory.Root, "out");
        ModelPreviewRequest[] sources =
        [
            new(ModelSource.Granny1, Path.Combine(directory.Root, "nested", "model.grn"), "first"),
            new(ModelSource.Glb, Path.Combine(directory.Root, "nested", "model.glb"), "second"),
            new(ModelSource.Ase, Path.Combine(directory.Root, "other.ase"), "third")
        ];
        var expected = GrannyExportLayout.PlanSources(sources.Select(source => source.Path), directory.Root)
            .ToDictionary(plan => plan.SourcePath, plan => GrannyExportLayout.ModelPath(output, plan.RelativeSourcePath));

        var targets = ModelBatchExportLayout.Plan(sources, directory.Root, output);

        Assert.Equal(sources.Length, targets.Count);
        foreach (var target in targets) Assert.Equal(expected[target.Source.Path], target.TargetPath);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Repeated naming identities are individually reserved without losing input handles or escaping the destination.</summary>
    [Fact]
    public void RepeatedInputNamesStillReserveDistinctTargets()
    {
        using var directory = new ModelExportTestDirectory();
        var output = Path.Combine(directory.Root, "out");
        var first = new ModelPreviewRequest(ModelSource.Granny1, Path.Combine(directory.Root, "same.grn"), "one");
        var second = first with { DisplayName = "two" };

        var targets = ModelBatchExportLayout.Plan([first, second], null, output);

        Assert.Same(first, targets[0].Source);
        Assert.Same(second, targets[1].Source);
        Assert.Equal(2, targets.Select(target => target.TargetPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(targets, target => Assert.Equal(output, Path.GetDirectoryName(target.TargetPath)));
        Assert.False(Directory.Exists(directory.Root));
    }
}
