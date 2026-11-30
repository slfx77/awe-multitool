// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks named companion lighting projection independently from image decoding and engine light parity.</summary>
public sealed class GrnCompanionMaterialProjectionTests
{
    private const string Registration = "  Sponge.Material  ";

    /// <summary>Material type and Shaded select lighting while Gouraud remains independent and appearance stays compatible.</summary>
    /// <param name="type">The authored material type.</param><param name="gouraud">The separate interpolation flag.</param>
    /// <param name="shaded">The textured lighting flag.</param><param name="unlit">The expected lighting-only result.</param>
    [Theory]
    [InlineData(0, 0, 0, true)]
    [InlineData(1, 0, 0, false)]
    [InlineData(1, 1, 0, false)]
    [InlineData(2, 0, 0, true)]
    [InlineData(2, 0, 1, false)]
    [InlineData(2, 1, 1, false)]
    public void LightingSwitchDoesNotChangeCompatibilityAppearance(int type, int gouraud, int shaded, bool unlit)
    {
        var sources = Sources();
        var textures = Textures();
        var prepared = Prepared(sources, textures);
        var binding = Binding(type, gouraud, shaded);
        var seen = new List<string>();
        var projected = prepared.WithCompanionMaterials(sources, textures, name =>
        {
            seen.Add(name);
            return binding;
        }, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { Registration }, seen);
        var before = Assert.Single(prepared.Materials);
        var after = Assert.Single(projected.Materials);
        Assert.Equal(unlit, after.Unlit);
        Assert.Equal(before.BaseColor, after.BaseColor);
        Assert.Equal(before.Texture, after.Texture);
        Assert.Equal(before.AlphaMode, after.AlphaMode);
        Assert.Equal(SceneAlphaMode.Blend, after.AlphaMode);
        Assert.Equal(before.AlphaCutoff, after.AlphaCutoff);
        Assert.Equal(before.DoubleSided, after.DoubleSided);
        Assert.Null(after.Source);
        Assert.Equal(prepared.Samplers, projected.Samplers);
        Assert.Same(prepared.Textures[0], projected.Textures[0]);
        Assert.True(before.Unlit);
        Assert.Empty(prepared.NativeStates);
        var state = Assert.Single(projected.NativeStates);
        Assert.Equal(SceneElementKind.Material, state.Target.Kind);
        Assert.Same(binding.Location, state.SourceLocation);
        Assert.Equal(binding.OriginalBytes.ToArray(), state.CopyRawContent());
        var copy = state.CopyRawContent();
        copy.AsSpan().Clear();
        Assert.Equal(binding.OriginalBytes.ToArray(), state.CopyRawContent());
        Assert.Contains(projected.Diagnostics, diagnostic => diagnostic.Code.EndsWith("lighting-projection", StringComparison.Ordinal));
        Assert.Contains(projected.Diagnostics, diagnostic => diagnostic.Code.EndsWith("compatibility-appearance", StringComparison.Ordinal));
    }

    /// <summary>Inspection retains encoded-source ownership and its unresolved pixel preparation after lighting projection.</summary>
    [Fact]
    public void InspectionRetainsPreparationRequirementAndRegistrationMetadata()
    {
        var sources = Sources();
        var textures = Textures();
        var original = GrnMaterialInspection.Prepare(sources, textures, null,
            cancellationToken: TestContext.Current.CancellationToken);
        var binding = Binding(2, 1, 1);
        var projected = original.WithCompanionMaterials(sources, textures, _ => binding,
            TestContext.Current.CancellationToken);
        var material = Assert.Single(projected.Materials);
        Assert.False(material.Unlit);
        Assert.NotNull(material.Source);
        Assert.Same(original.Materials[0].Source!.RequiredPreparation, material.Source.RequiredPreparation);
        Assert.Same(original.SourceImages, projected.SourceImages);
        Assert.Empty(projected.Textures);
        Assert.Empty(projected.Samplers);
        using var slot = JsonDocument.Parse(Assert.Single(projected.NativeStates,
            state => state.Kind == "awt.grn.texture-slot").PayloadJson);
        Assert.Equal(Registration, slot.RootElement.GetProperty("registrationName").GetString());
    }

    /// <summary>No resolver preserves identity; a filename never substitutes for missing original registration metadata.</summary>
    [Fact]
    public void MissingRegistrationDoesNotGuessFromFilename()
    {
        var sources = Sources();
        GrnTextureSource[] textures = [new("Sponge.Material.bmp", [])];
        var prepared = Prepared(sources, textures);
        Assert.Same(prepared, prepared.WithCompanionMaterials(sources, textures, null,
            TestContext.Current.CancellationToken));
        var projected = prepared.WithCompanionMaterials(sources, textures,
            _ => throw new InvalidOperationException("A filename must not become a registration key."),
            TestContext.Current.CancellationToken);
        Assert.Same(prepared.Materials[0], projected.Materials[0]);
        Assert.Contains(projected.Diagnostics, diagnostic => diagnostic.Code.EndsWith("registration-missing", StringComparison.Ordinal));
    }

    /// <summary>A missing named material keeps the original compatibility surface with an explicit unresolved diagnostic.</summary>
    [Fact]
    public void MissingBindingRemainsExplicit()
    {
        var sources = Sources();
        var textures = Textures();
        var prepared = Prepared(sources, textures);
        var projected = prepared.WithCompanionMaterials(sources, textures, _ => null,
            TestContext.Current.CancellationToken);
        Assert.Same(prepared.Materials[0], projected.Materials[0]);
        Assert.Contains(projected.Diagnostics, diagnostic => diagnostic.Code.EndsWith("binding-missing", StringComparison.Ordinal));
    }

    /// <summary>Unknown textured lighting bits remain raw evidence without inventing an authored lighting decision.</summary>
    [Fact]
    public void UnknownShadedFlagRetainsRawEvidenceAndOriginalSurface()
    {
        var sources = Sources();
        var textures = Textures();
        var prepared = Prepared(sources, textures);
        var binding = Binding(2, 1, 7);
        var projected = prepared.WithCompanionMaterials(sources, textures, _ => binding,
            TestContext.Current.CancellationToken);
        Assert.Same(prepared.Materials[0], projected.Materials[0]);
        Assert.Equal(binding.OriginalBytes.ToArray(), Assert.Single(projected.NativeStates).CopyRawContent());
        Assert.Contains(projected.Diagnostics, diagnostic => diagnostic.Code.EndsWith("lighting-unknown", StringComparison.Ordinal));
    }

    /// <summary>Callback exceptions propagate unchanged and callback-triggered cancellation cannot publish a projection.</summary>
    [Fact]
    public void CallbackFailureAndCancellationRemainOriginal()
    {
        var sources = Sources();
        var textures = Textures();
        var prepared = Prepared(sources, textures);
        var expected = new IOException("Original companion lookup failure.");
        Assert.Same(expected, Assert.Throws<IOException>(() => prepared.WithCompanionMaterials(sources, textures,
            _ => throw expected, TestContext.Current.CancellationToken)));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var binding = Binding(2, 1, 1);
        var error = Assert.ThrowsAny<OperationCanceledException>(() => prepared.WithCompanionMaterials(sources, textures,
            _ => { cancellation.Cancel(); return binding; }, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Empty(prepared.NativeStates);
    }

    /// <summary>Repeated source occurrences cannot grow copied native material payload beyond the aggregate ceiling.</summary>
    [Fact]
    public void NativeMaterialCopyBudgetCountsEveryTarget()
    {
        var sources = Enumerable.Repeat(new GrnMaterialSource(Vector4.One, 0), 17).ToArray();
        var textures = Textures();
        var prepared = Prepared(sources, textures);
        var binding = Binding(2, 1, 1, OmMaterialFile.MaximumSourcePayloadBytes);
        Assert.Throws<NotSupportedException>(() => prepared.WithCompanionMaterials(sources, textures, _ => binding,
            TestContext.Current.CancellationToken));
        Assert.Empty(prepared.NativeStates);
        Assert.All(prepared.Materials, material => Assert.True(material.Unlit));
    }

    /// <summary>Repeated long registration names cannot amplify small raw materials into unbounded native JSON.</summary>
    [Fact]
    public void NativeMaterialMetadataBudgetCountsRepeatedNames()
    {
        var sources = Enumerable.Repeat(new GrnMaterialSource(Vector4.One, 0), 129).ToArray();
        var name = new string('N', SceneNativeState.MaximumPayloadCharacters / 16);
        GrnTextureSource[] textures = [new("unrelated-file.bmp", []) { RegistrationName = name }];
        var prepared = Prepared(sources, textures);
        var binding = Binding(2, 1, 1, registrationName: name);
        Assert.Throws<NotSupportedException>(() => prepared.WithCompanionMaterials(sources, textures, _ => binding,
            TestContext.Current.CancellationToken));
        Assert.Empty(prepared.NativeStates);
    }

    /// <summary>Supplies one original material slot with a nondefault compatibility color.</summary>
    /// <returns>The original source material sequence.</returns>
    private static GrnMaterialSource[] Sources() => [new(new Vector4(.2f, .3f, .4f, .8f), 0)];

    /// <summary>Keeps an artist filename independent from the exact registered material name.</summary>
    /// <returns>The original texture slot without encoded pixel candidates.</returns>
    private static GrnTextureSource[] Textures() =>
        [new("unrelated-file.bmp", []) { RegistrationName = Registration }];

    /// <summary>Prepares existing soft-alpha behavior using already prepared test bytes, without pixel decoding.</summary>
    /// <param name="sources">Original material slots.</param><param name="textures">Original texture slots.</param>
    /// <returns>The production preparation before companion lighting interpretation.</returns>
    private static GrnMaterialPreparation Prepared(GrnMaterialSource[] sources, GrnTextureSource[] textures) =>
        GrnMaterialPreparation.Prepare(sources, textures, _ => new ModelTexture
        {
            Name = "unrelated-file",
            PngBytes = [1, 2, 3],
            Width = 1,
            Height = 1,
            HasTransparency = true,
            HasSoftAlpha = true
        }, TestContext.Current.CancellationToken);

    /// <summary>Builds and strictly parses original revision-one fields and optional bounded trailer padding.</summary>
    /// <param name="type">The source material layout.</param><param name="gouraud">Exact interpolation flag.</param>
    /// <param name="shaded">Exact textured-lighting flag.</param><param name="length">Optional complete source byte count.</param>
    /// <param name="registrationName">Optional exact source name overriding the ordinary fixture registration.</param>
    /// <returns>An owning named companion binding with exact occurrence provenance.</returns>
    private static GrnOmtMaterialBinding Binding(int type, int gouraud, int shaded, int length = 0,
        string? registrationName = null)
    {
        var minimum = type switch
        {
            0 => 18,
            1 => 38,
            _ => 42
        };
        var bytes = new byte[Math.Max(minimum, length)];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, 1);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), (ushort)type);
        var colors = type == 0 ? 3 : 12;
        for (var channel = 0; channel < colors; channel++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(10 + channel * 2), (ushort)(40000 + channel));
        }
        if (type != 0) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(34), (ushort)gouraud);
        if (type == 2) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(36), (ushort)shaded);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(minimum - 2), 3);
        var material = OmMaterialFile.ParseSource(bytes, registrationName ?? Registration, TestContext.Current.CancellationToken);
        return new GrnOmtMaterialBinding(material, new SceneSourceLocation("fixture:actor.omt/occurrence:2",
            "3DMa:7/directory:4", 20, bytes.Length), bytes, 7, 4);
    }
}
