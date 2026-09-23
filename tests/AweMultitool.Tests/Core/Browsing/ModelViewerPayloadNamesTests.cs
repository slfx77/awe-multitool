using AweMultitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Verifies that staged browser payload identities cannot overlap another retained viewer or bundled assets.</summary>
public sealed class ModelViewerPayloadNamesTests
{
    /// <summary>Two retained controls using the same local generation receive disjoint names and cleanup admission.</summary>
    [Fact]
    public void SeparateOwnersCannotClaimEachOthersPayloads()
    {
        var first = new ModelViewerPayloadNames();
        var second = new ModelViewerPayloadNames();
        var firstName = first.FileName(1);
        var secondName = second.FileName(1);
        Assert.NotEqual(firstName, secondName);
        Assert.NotEqual(first.SearchPattern, second.SearchPattern);
        Assert.True(first.TryGetGeneration(firstName, out var generation));
        Assert.Equal(1, generation);
        Assert.False(first.TryGetGeneration(secondName, out generation));
        Assert.Equal(0, generation);
        Assert.False(second.TryGetGeneration(firstName, out _));
        Assert.False(first.TryGetGeneration("payload-1.glb", out _));
        Assert.False(first.TryGetGeneration("mesh-viewer.html", out _));
    }

    /// <summary>Both ordinary and maximum identities preserve their exact positive generation without paths.</summary>
    /// <param name="generation">A supported load identity, including the signed integer boundary.</param>
    [Theory]
    [InlineData(17L)]
    [InlineData(long.MaxValue)]
    public void RoundTripsCanonicalPositiveGeneration(long generation)
    {
        var names = new ModelViewerPayloadNames();
        var fileName = names.FileName(generation);
        Assert.Equal(fileName, Path.GetFileName(fileName));
        Assert.True(names.TryGetGeneration(fileName, out var parsed));
        Assert.Equal(generation, parsed);
        Assert.False(names.TryGetGeneration("outside/" + fileName, out _));
        Assert.False(names.TryGetGeneration("outside\\" + fileName, out _));
    }

    /// <summary>Even a matching owner prefix cannot authorize malformed, noncanonical or trailing file names.</summary>
    /// <param name="suffix">An invalid suffix appended to this owner's otherwise valid private prefix.</param>
    [Theory]
    [InlineData("0.glb")]
    [InlineData("01.glb")]
    [InlineData("+1.glb")]
    [InlineData("-1.glb")]
    [InlineData("9223372036854775808.glb")]
    [InlineData("1.glb.tmp")]
    [InlineData("1.GLB")]
    [InlineData("1/2.glb")]
    [InlineData("1\\2.glb")]
    public void RejectsUnownedOrNoncanonicalSuffix(string suffix)
    {
        var names = new ModelViewerPayloadNames();
        var canonical = names.FileName(1);
        var prefix = canonical[..^"1.glb".Length];
        Assert.False(names.TryGetGeneration(prefix + suffix, out var generation));
        Assert.Equal(0, generation);
    }

    /// <summary>Generation zero and negative identities cannot create a staged filename.</summary>
    /// <param name="generation">An invalid nonpositive load identity.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void RejectsNonpositiveGeneration(long generation)
    {
        var names = new ModelViewerPayloadNames();
        Assert.Throws<ArgumentOutOfRangeException>(() => names.FileName(generation));
    }
}
