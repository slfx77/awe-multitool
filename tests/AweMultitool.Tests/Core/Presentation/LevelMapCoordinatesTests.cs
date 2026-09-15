using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.Core.Maps;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks the level overview's actual normalized axes and complete source-scenario identity.</summary>
public sealed class LevelMapCoordinatesTests
{
    /// <summary>Map focus preserves normalized X/Z and discards only Y elevation when projecting from 3D.</summary>
    [Fact]
    public void OverviewCoordinatesPreserveSceneAxesWithoutRescalingOrFlipping()
    {
        var coordinates = LevelMapCoordinates.Create(Scenario("level.omt", "level.gam"));
        Assert.Equal("scene units", coordinates.Units);
        Assert.Null(coordinates.CellId);
        Assert.True(coordinates.TryToWorld(new MapPoint(-12.5, 47.25), out var world));
        Assert.Equal(new Vector3(-12.5f, 0, 47.25f), world);
        Assert.True(coordinates.TryFromWorld(new Vector3(-12.5f, 81, 47.25f), out var point));
        Assert.Equal(new MapPoint(-12.5, 47.25), point);
    }

    /// <summary>Recomposition retains its coordinate frame, while different populations or containers cannot exchange focus.</summary>
    [Fact]
    public void BothContainerAndEntityFileDistinguishWorldIdentity()
    {
        var original = LevelMapCoordinates.Create(Scenario("shared.omt", "first.gam"));
        var repeated = LevelMapCoordinates.Create(Scenario("shared.omt", "first.gam"));
        var otherPopulation = LevelMapCoordinates.Create(Scenario("shared.omt", "second.gam"));
        var otherGeometry = LevelMapCoordinates.Create(Scenario("other.omt", "first.gam"));
        Assert.True(original.HasSameFrame(repeated));
        Assert.False(original.HasSameFrame(otherPopulation));
        Assert.False(original.HasSameFrame(otherGeometry));
        Assert.NotEqual(original.WorldId, otherPopulation.WorldId);
        Assert.NotEqual(original.WorldId, otherGeometry.WorldId);
    }

    /// <summary>Builds portable source identities without creating fixture files or opening private game data.</summary>
    private static LevelScenario Scenario(string container, string entities) =>
        new(Path.Combine("level-map-fixtures", container), Path.Combine("level-map-fixtures", entities));
}
