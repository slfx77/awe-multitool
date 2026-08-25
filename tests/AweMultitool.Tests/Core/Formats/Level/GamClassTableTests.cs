using AweMultitool.Core.Formats.Level;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>
/// Gates for the entity class table recovered from <c>Neutron.exe</c> — the mapping that gives
/// <c>.gam</c> objects their 3D bodies and levels their skies.
/// </summary>
public sealed class GamClassTableTests
{
    [Fact]
    public void RegistryHoldsEveryEngineClass()
    {
        // The engine's own registry at VA 0x4f2928 has 121 records (one '----' separator skipped).
        Assert.Equal(121, GamClassTable.Default.Entries.Count);
    }

    [Fact]
    public void CodesResolveToTheirClasses()
    {
        Assert.Equal("C3DPhoneBooth", GamClassTable.Default.Find("3PHO")?.Class);
        Assert.Equal("C3DJimmy", GamClassTable.Default.Find("3JIM")?.Class);
        Assert.Equal("C3DRock", GamClassTable.Default.Find("3ROK")?.Class);
        Assert.Null(GamClassTable.Default.Find("XXXX"));
    }

    [Fact]
    public void CompiledInContainersAreRecovered()
    {
        // The booth's constructor pushes phone.omt (VA 0x43579e); the container's only shape is 0.
        var booth = GamClassTable.Default.Find("3PHO");
        Assert.Equal("phone.omt", booth?.Omt);
        Assert.Equal(0, booth?.OmtIndex);

        // C3DRock loads objectslevel5a.omt shape 10 (rock03) — the class behind 99 placements.
        var rock = GamClassTable.Default.Find("3ROK");
        Assert.Equal("objectslevel5a.omt", rock?.Omt);
        Assert.Equal(10, rock?.OmtIndex);

        // trash02 in objects.omt.
        var trashCan = GamClassTable.Default.Find("3TRS");
        Assert.Equal("objects.omt", trashCan?.Omt);
        Assert.Equal(4, trashCan?.OmtIndex);
    }

    [Fact]
    public void LevelSkiesMatchTheLoaders()
    {
        var table = GamClassTable.Default;

        // Three-way loaders switch on the SCENE counter; the table carries the day default.
        Assert.Equal("bluesky3.omt", table.SkyFor("level1"));
        Assert.Equal("bluesky3.omt", table.SkyFor("level2b"));
        Assert.Equal("nightsky.omt", table.SkyFor("level3"));
        Assert.Equal("skylevel5.omt", table.SkyFor("level5"));
        Assert.Equal("space.omt", table.SkyFor("level7"));

        // Three-way in code, but its content is gated to scene 460-480: only the night arm runs.
        Assert.Equal("nightsky.omt", table.SkyFor("level4c"));

        // Interiors and the VR rooms load none.
        Assert.Null(table.SkyFor("level1a"));
        Assert.Null(table.SkyFor("vr01"));
    }
}
