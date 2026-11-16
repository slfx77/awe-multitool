// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises selected OMT inspection through real sequential cabinet records and the Shared operation lifetime.</summary>
public sealed class OmtCabinetModelWorkflowTests
{
    /// <summary>Uncompressed and compressed duplicate filenames preserve exact record identities, shape selection and encoded canvas content.</summary>
    /// <returns>Completion after both model inspections and independent source reopens retire their inputs.</returns>
    [Fact]
    public async Task DuplicateCabinetRecordsInspectTheirOwnSelectedOmtShape()
    {
        var token = TestContext.Current.CancellationToken;
        using var canvas = new OmtThumbnailFixture();
        var secondCanvas = (byte[])canvas.Payload.Clone();
        secondCanvas[^1] ^= 0x40;
        byte[][] canvases = [canvas.Payload, secondCanvas];
        var containers = canvases.Select(static payload => OmtNativePreviewAdmissionTests.Container(payload)).ToArray();
        const string originalPath = "models/repeated.omt";
        using var cabinet = new CabinetFixture((originalPath, containers[0], false), (originalPath, containers[1], true));
        await using var source = new InstallShieldAssetSource(cabinet.Header);
        var entries = new List<AssetEntry>();
        await foreach (var entry in source.EnumerateAsync(cancellationToken: token)) entries.Add(entry);
        Assert.Equal(2, entries.Count);
        Assert.NotEqual(entries[0].Reference, entries[1].Reference);
        Assert.All(source.Catalog, entry => Assert.Equal(originalPath, entry.OriginalPath));

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var item = new ModelSourceItem(source, entry);
            var input = ModelInputItem.ContainerEntry(item, cabinet.Header, originalPath, explicitlyNamed: true);
            var request = ModelWorkflow.CreateInspectionRequest(input, .01, omtShapeOrdinal: 1, cancellationToken: token);

            var result = await ModelWorkflow.InfoAsync(request, ModelWorkflowTestMemory.CreateGate(), token);

            Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
            Assert.Equal(0, result.ExitCode);
            Assert.Equal(originalPath, result.File);
            Assert.Equal(entry.Reference, result.Reference);
            Assert.Equal(entry.Provenance, result.Provenance);
            Assert.NotNull(result.Document);
            Assert.Equal("awt.omt", result.Document.Format);
            Assert.Equal("repeated", result.Document.Name);
            Assert.Equal($"{entry.Reference}/omt-shape:1", result.Document.SourceIdentity);
            Assert.Equal(3, result.Document.Vertices);
            Assert.Equal(1, result.Document.Faces);
            Assert.Equal(.01, result.Document.Units!.MetersPerUnit);
            Assert.True(result.Document.NativeStateCount > 0);
            var texture = Assert.Single(result.Document.Textures);
            Assert.Equal("artwork", texture.Name);
            Assert.Equal("OmCv", texture.Container);
            Assert.Equal(3, texture.Width);
            Assert.Equal(2, texture.Height);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(canvases[index])), texture.Sha256);
            Assert.NotNull(result.Coverage);
            Assert.Equal(entry.Reference, result.Coverage.Source);
            Assert.Equal(18, result.Coverage.TotalCount);
            Assert.Equal(1, result.Coverage.TypedCount);
            Assert.Equal(3, result.Coverage.DroppedCount);
            Assert.Equal(ModelSourceCoverageKind.Typed, result.Coverage.GetClassification("omt.chunk:1").Kind);
            Assert.Equal(ModelSourceCoverageKind.Dropped, result.Coverage.GetClassification("omt.chunk:0").Kind);
            Assert.Null(result.UnretiredInput);
            Assert.Null(result.UnretiredCache);
            Assert.Null(result.CleanupFailure);

            await using var reopened = await source.OpenReadAsync(entry.Reference, token);
            Assert.False(reopened.CanSeek);
            var exactBytes = new byte[containers[index].Length];
            await reopened.ReadExactlyAsync(exactBytes, token);
            Assert.Equal(containers[index], exactBytes);
            Assert.Equal(-1, reopened.ReadByte());
        }
    }
}
