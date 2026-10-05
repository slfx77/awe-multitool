using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks endpoint output compatibility and collision ordering without opening source payloads.</summary>
public sealed class AudioExportPlanTests
{
    /// <summary>Explicit GUI reservations can precede request order; CLI first use follows its discovery order.</summary>
    /// <param name="reserveFirst">Whether the GUI has already reserved the later-requested source.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContainerFoldersFollowReservationsWithoutSortingRequests(bool reserveFirst)
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output");
        var first = Sound(Path.Combine("z", "effects.omt"), "first");
        var second = Sound(Path.Combine("a", "effects.omt"), "second");
        if (reserveFirst) plan.ReserveContainer(first.SourcePath);

        var secondRequest = plan.Plan(second);
        var firstRequest = plan.Plan(first);

        Assert.Equal(Path.Combine("output", reserveFirst ? "effects-omt" : "effects"), secondRequest.OutputDirectory);
        Assert.Equal(Path.Combine("output", reserveFirst ? "effects" : "effects-omt"), firstRequest.OutputDirectory);
        Assert.Equal("second", secondRequest.OutputName);
        Assert.Equal("first", firstRequest.OutputName);
        Assert.Same(second, secondRequest.Reference);
        Assert.Same(first, firstRequest.Reference);
        Assert.Same(reader, firstRequest.Reader);
        Assert.Null(firstRequest.PreparedPayload);
    }

    /// <summary>Repeated case variants of one source retain its folder and chunk scope; the loose folder stays reserved.</summary>
    [Fact]
    public void ContainerReservationsAreIdempotentAndCaseInsensitive()
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output");
        var first = Sound(Path.Combine("install", "loose.omt"), "voice");
        plan.ReserveContainer(first.SourcePath);
        plan.ReserveContainer(first.SourcePath.ToUpperInvariant());

        var firstRequest = plan.Plan(first);
        var repeatRequest = plan.Plan(first with { SourcePath = first.SourcePath.ToUpperInvariant(), Offset = 96 });
        var otherRequest = plan.Plan(Sound(Path.Combine("other", "loose.omt"), "voice"));

        Assert.Equal(Path.Combine("output", "loose-omt"), firstRequest.OutputDirectory);
        Assert.Equal(firstRequest.OutputDirectory, repeatRequest.OutputDirectory);
        Assert.Equal("voice-2", repeatRequest.OutputName);
        Assert.Equal(96, repeatRequest.Reference!.Offset);
        Assert.Equal(Path.Combine("output", "loose-omt-2"), otherRequest.OutputDirectory);
        Assert.Equal("voice", otherRequest.OutputName);
    }

    /// <summary>CLI source identity preserves distinct case-only paths while GUI grouping retains its existing folding.</summary>
    /// <param name="cliComparison">Whether source paths keep ordinal CLI identity instead of GUI case folding.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceComparisonPreservesEndpointCaseSemantics(bool cliComparison)
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output", cliComparison ? StringComparer.Ordinal : null);

        var first = plan.Plan(Sound("effects.omt", "voice"));
        var second = plan.Plan(Sound("EFFECTS.omt", "voice"));

        Assert.Equal(Path.Combine("output", "effects"), first.OutputDirectory);
        Assert.Equal(Path.Combine("output", cliComparison ? "EFFECTS-omt" : "effects"), second.OutputDirectory);
        Assert.Equal(cliComparison ? "voice" : "voice-2", second.OutputName);
    }

    /// <summary>Portable name collisions are scoped independently for live and recovered sounds from each container.</summary>
    [Fact]
    public void SanitizedChunkNamesKeepIndependentOriginAndContainerScopes()
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output");
        var live = Sound("CON.omt", "bad?");

        var firstLive = plan.Plan(live);
        var secondLive = plan.Plan(live with { Name = "bad*", Offset = 96 });
        var recovered = plan.Plan(live with { Origin = AudioOrigin.Recovered, Offset = 192 });
        var secondRecovered = plan.Plan(live with { Origin = AudioOrigin.Recovered, Name = "bad*", Offset = 288 });
        var otherContainer = plan.Plan(Sound("_CON.omt", "bad*"));

        Assert.Equal(Path.Combine("output", "_CON"), firstLive.OutputDirectory);
        Assert.Equal("bad_", firstLive.OutputName);
        Assert.Equal("bad_-2", secondLive.OutputName);
        Assert.Equal(Path.Combine("output", "_CON", "recovered"), recovered.OutputDirectory);
        Assert.Equal(recovered.OutputDirectory, secondRecovered.OutputDirectory);
        Assert.Equal("bad_", recovered.OutputName);
        Assert.Equal("bad_-2", secondRecovered.OutputName);
        Assert.Equal(Path.Combine("output", "_CON-omt"), otherContainer.OutputDirectory);
        Assert.Equal("bad_", otherContainer.OutputName);
    }

    /// <summary>Finishing a CLI container releases its item names without changing folder reservations or another source's scope.</summary>
    [Fact]
    public void ReleasedContainerNamesLeaveOtherScopesAndFoldersIntact()
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output", StringComparer.Ordinal);
        var first = Sound(Path.Combine("first", "effects.omt"), "voice");
        var second = Sound(Path.Combine("second", "effects.omt"), "voice");
        var initial = plan.Plan(first);
        plan.Plan(first with { Origin = AudioOrigin.Recovered });
        plan.Plan(second);

        plan.ReleaseContainerNames(first.SourcePath);
        plan.ReleaseContainerNames(first.SourcePath);
        plan.ReleaseContainerNames("unknown.omt");

        var resumed = plan.Plan(first);
        var recovered = plan.Plan(first with { Origin = AudioOrigin.Recovered });
        var other = plan.Plan(second);
        var third = plan.Plan(Sound(Path.Combine("third", "effects.omt"), "voice"));
        Assert.Equal(initial.OutputDirectory, resumed.OutputDirectory);
        Assert.Equal("voice", resumed.OutputName);
        Assert.Equal("voice", recovered.OutputName);
        Assert.Equal(Path.Combine("output", "effects", "recovered"), recovered.OutputDirectory);
        Assert.Equal(Path.Combine("output", "effects-omt"), other.OutputDirectory);
        Assert.Equal("voice-2", other.OutputName);
        Assert.Equal(Path.Combine("output", "effects-omt-2"), third.OutputDirectory);
    }

    /// <summary>Loose sounds preserve relative folders and resolve extension and case collisions in request order.</summary>
    [Fact]
    public void LooseSoundsRetainTreeAndCollisionSuffixes()
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output");

        var first = plan.Plan(Loose("voices/line.wav", "line"));
        var extensionCollision = plan.Plan(Loose("voices/line.sbv", "line"));
        var caseCollision = plan.Plan(Loose("voices/LINE.wav", "LINE"));
        var otherFolder = plan.Plan(Loose("other/line.wav", "line"));

        Assert.Equal(Path.Combine("output", "loose"), first.OutputDirectory);
        Assert.Equal(first.OutputDirectory, extensionCollision.OutputDirectory);
        Assert.Equal("voices/line", first.OutputName);
        Assert.Equal("voices/line-sbv", extensionCollision.OutputName);
        Assert.Equal("voices/LINE-wav", caseCollision.OutputName);
        Assert.Equal("other/line", otherFolder.OutputName);
    }

    /// <summary>A direct loose CLI input retains its root and original name without consuming directory-layout reservations.</summary>
    [Fact]
    public void DirectLooseInputPreservesRootAndDoesNotReserveNames()
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output");
        var direct = Loose("CON.wav", "CON") with { RelativePath = "" };

        var first = plan.PlanDirectLoose(direct);
        var repeated = plan.PlanDirectLoose(direct);
        var directoryRequest = plan.Plan(direct with { RelativePath = "CON.wav" });

        Assert.Equal("output", first.OutputDirectory);
        Assert.Equal("CON", first.OutputName);
        Assert.Equal(first.OutputName, repeated.OutputName);
        Assert.Same(direct, first.Reference);
        Assert.Same(reader, first.Reader);
        Assert.Equal(Path.Combine("output", "loose"), directoryRequest.OutputDirectory);
        Assert.Equal("_CON", directoryRequest.OutputName);
    }

    /// <summary>The direct-file path cannot accidentally flatten a container or recovered occurrence.</summary>
    /// <param name="origin">A non-loose source provenance.</param>
    [Theory]
    [InlineData(AudioOrigin.LiveChunk)]
    [InlineData(AudioOrigin.Recovered)]
    public void DirectLooseInputRejectsContainerOccurrences(AudioOrigin origin)
    {
        using var reader = new AudioExportReadSession();
        var plan = new AudioExportPlan(reader, "output");
        var reference = Sound("sounds.omt", "voice") with { Origin = origin };

        Assert.Throws<ArgumentException>(() => plan.PlanDirectLoose(reference));
        var expected = origin == AudioOrigin.Recovered
            ? Path.Combine("output", "sounds", "recovered")
            : Path.Combine("output", "sounds");
        Assert.Equal(expected, plan.Plan(reference).OutputDirectory);
    }

    /// <summary>Creates an occurrence with conspicuous retained range and chunk identity, without a real backing file.</summary>
    /// <param name="sourcePath">The synthetic source path supplying the output container stem.</param>
    /// <param name="name">The authored chunk name.</param>
    /// <returns>A live occurrence whose complete identity must be borrowed unchanged by planning.</returns>
    private static AudioRef Sound(string sourcePath, string name)
    {
        return new AudioRef
        {
            Origin = AudioOrigin.LiveChunk,
            SourcePath = sourcePath,
            Name = name,
            ChunkId = 7,
            Offset = 32,
            Length = 64
        };
    }

    /// <summary>Creates a loose source whose relative pathname controls directory-layout output names.</summary>
    /// <param name="relativePath">The root-relative loose pathname.</param>
    /// <param name="name">The original filename stem used for direct CLI inputs.</param>
    /// <returns>A captured loose source; no file is created or opened.</returns>
    private static AudioRef Loose(string relativePath, string name)
    {
        return new AudioRef
        {
            Origin = AudioOrigin.LooseFile,
            SourcePath = Path.Combine("install", relativePath),
            RelativePath = relativePath,
            Name = name,
            Length = 64
        };
    }
}
