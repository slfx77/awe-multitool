// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks the actual model catalog without leaking legacy formats or inventing source-unit knowledge.</summary>
public sealed class ModelFormatsCommandTests
{
    /// <summary>The metadata-only route needs no selected model or unit assumptions and accepts invariant JSON output.</summary>
    /// <param name="json">Whether to select the JSON output switch.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutesWithoutInputOrSourceAssumptions(bool json)
    {
        string[] arguments = json ? ["mesh", "formats", "--json"] : ["mesh", "formats"];
        var parsed = Program.BuildRootCommand().Parse(arguments);

        Assert.Empty(parsed.Errors);
        Assert.Equal("formats", parsed.CommandResult.Command.Name);
        Assert.Empty(parsed.CommandResult.Command.Arguments);
        var option = Assert.IsType<Option<bool>>(Assert.Single(parsed.CommandResult.Command.Options));
        Assert.Equal("--json", option.Name);
        Assert.Equal(json, parsed.GetValue(option));
        Assert.True(Program.IsCliMode(arguments));
        Assert.NotEmpty(ModelFormatsCommand.Create().Parse(["unused.ase"]).Errors);
    }

    /// <summary>The catalog retains only current registrations and describes the implemented source profiles without known physical units.</summary>
    [Fact]
    public void ActualCatalogKeepsRegisteredProfilesAndUnknownUnits()
    {
        var catalog = ModelWorkflow.CreateFormatCatalog(TestContext.Current.CancellationToken);

        Assert.Equal(["awt.ase", "awt.omt", "awt.grn", "awt.gr2"], catalog.Readers.Select(reader => reader.FormatId));
        Assert.Equal(["glb", "blend"], catalog.Writers.Select(writer => writer.Format));
        Assert.All(catalog.Readers, reader =>
        {
            Assert.True(reader.MetadataAvailable);
            Assert.True(reader.SupportsInspectionWithoutPixelDecoding);
            Assert.NotNull(reader.Metadata);
            Assert.Equal(SceneValueProvenance.Unknown, reader.Metadata.DefaultUnits.Provenance);
            Assert.Null(reader.Metadata.DefaultUnits.Evidence);
            Assert.Contains("source-meters-per-unit", reader.Metadata.UnitPolicy, StringComparison.Ordinal);
            Assert.Contains("Assumed", reader.Metadata.UnitPolicy, StringComparison.Ordinal);
        });
        Assert.All(catalog.Writers, writer =>
        {
            Assert.True(writer.SupportsResolvedFidelity);
            Assert.True(writer.MetadataAvailable);
            Assert.NotNull(writer.Metadata);
            Assert.NotEmpty(writer.Metadata.AdmissionRules);
        });
    }

    /// <summary>The actual command emits one catalog on its selected channel without presenting unknown units as meters.</summary>
    /// <param name="json">Whether to write the shared JSON schema instead of text.</param>
    /// <returns>Completion after output with every borrowed channel still open.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualCommandKeepsCatalogOutputAndBorrowedChannels(bool json)
    {
        var token = TestContext.Current.CancellationToken;
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var report = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelFormatsCommand.ExecuteAsync(json, text, report, error, token);

        Assert.Equal(0, exitCode);
        Assert.Empty(error.ToString());
        Assert.True(report.CanWrite);
        if (json)
        {
            Assert.Empty(text.ToString());
            using var document = JsonDocument.Parse(report.ToArray());
            Assert.Equal("multitool.mesh-formats/1", document.RootElement.GetProperty("schema").GetString());
            var readers = document.RootElement.GetProperty("readers").EnumerateArray().ToArray();
            var writers = document.RootElement.GetProperty("writers").EnumerateArray().ToArray();
            Assert.Equal(["awt.ase", "awt.omt", "awt.grn", "awt.gr2"],
                readers.Select(reader => reader.GetProperty("formatId").GetString()));
            Assert.Equal(["glb", "blend"], writers.Select(writer => writer.GetProperty("format").GetString()));
            Assert.All(readers, reader =>
            {
                Assert.True(reader.GetProperty("supportsInspectionWithoutPixelDecoding").GetBoolean());
                Assert.True(reader.GetProperty("metadataAvailable").GetBoolean());
                var units = reader.GetProperty("metadata").GetProperty("defaultUnits");
                Assert.Equal("Unknown", units.GetProperty("provenance").GetString());
                Assert.Equal(JsonValueKind.Null, units.GetProperty("evidence").ValueKind);
            });
            Assert.All(writers, writer => Assert.True(writer.GetProperty("supportsResolvedFidelity").GetBoolean()));
        }
        else
        {
            Assert.Equal(0, report.Length);
            var output = text.ToString();
            foreach (var id in new[] { "awt.ase", "awt.omt", "awt.grn", "awt.gr2" })
                Assert.Contains($"reader: {id}", output, StringComparison.Ordinal);
            Assert.Contains("writer: glb", output, StringComparison.Ordinal);
            Assert.Contains("writer: blend", output, StringComparison.Ordinal);
            Assert.Contains("  units: Unknown", output, StringComparison.Ordinal);
            Assert.DoesNotContain("  units: 1 meters per source unit", output, StringComparison.Ordinal);
        }
        await text.WriteAsync("still open".AsMemory(), token);
        await error.WriteAsync("still open".AsMemory(), token);
    }

    /// <summary>Pre-canceled catalog capture returns 130 before writing or closing any borrowed output.</summary>
    /// <param name="json">Whether JSON was selected.</param>
    /// <returns>Completion after the canceled command returns.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreCanceledCatalogLeavesBorrowedChannelsUntouched(bool json)
    {
        var token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var report = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await ModelFormatsCommand.ExecuteAsync(json, text, report, error, cancellation.Token);

        Assert.Equal(130, exitCode);
        Assert.Empty(text.ToString());
        Assert.Empty(error.ToString());
        Assert.Equal(0, report.Length);
        Assert.True(report.CanWrite);
        await text.WriteAsync("still open".AsMemory(), token);
        await error.WriteAsync("still open".AsMemory(), token);
    }
}
