using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Guards the historical oracle's capture-era domain without generating or replacing expected GLBs.</summary>
public sealed class LegacyGltfBaselineTests
{
    /// <summary>Post-capture native declarations cannot silently reuse an older fixture's expected bytes.</summary>
    [Fact]
    public void NativeStateDeclarationsRefuseTheHistoricalOracle()
    {
        var source = new LegacyModelDocument { Name = "post-capture-native-state" };
        var state = new SceneNativeState(new SceneElementRef(SceneElementKind.Document),
            "fixture.legacy-oracle", 1, "{}");
        source.NativeStates.Add(state);

        var failure = Assert.Throws<NotSupportedException>(() => LegacyGltfBaseline.Read(source, false));

        Assert.Contains("native-state", failure.Message, StringComparison.Ordinal);
        Assert.Same(state, Assert.Single(source.NativeStates));
    }
}
