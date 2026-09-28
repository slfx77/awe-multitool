using System.Buffers.Binary;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Composes existing independently authored shape, material and canvas fixtures in an occurrence-preserving OMT directory.</summary>
internal sealed class ArchiveModelPreviewFixture : IDisposable
{
    private readonly OmtAssetSourceFixture _container;

    /// <summary>Creates duplicate shape IDs with distinct geometry, one collision shape and their shared companions.</summary>
    /// <param name="malformedShape">Writes an invalid negative point count into the first shape only.</param>
    /// <param name="duplicateMaterial">Adds an ambiguous occurrence of material ID ten.</param>
    /// <param name="duplicateCanvas">Adds an ambiguous occurrence of canvas ID forty-two.</param>
    internal ArchiveModelPreviewFixture(bool malformedShape = false, bool duplicateMaterial = false, bool duplicateCanvas = false)
    {
        using var artwork = new OmtThumbnailFixture();
        var original = OmtNativePreviewAdmissionTests.Container(artwork.Payload);
        var entries = OmtFile.GetFileList(original);
        var first = entries[0];
        var shape = original.AsSpan(checked((int)first.Offset), checked((int)first.Size)).ToArray();
        var secondShape = (byte[])shape.Clone();
        // The independent fixture declares 3DSP/revision, 38 header bytes, then the point count and first X.
        BinaryPrimitives.WriteSingleBigEndian(secondShape.AsSpan(50), 9);
        if (malformedShape) BinaryPrimitives.WriteInt32BigEndian(shape.AsSpan(46), -1);
        var collision = entries[2];
        var collisionShape = original.AsSpan(checked((int)collision.Offset), checked((int)collision.Size)).ToArray();
        var material = entries.Single(entry => entry.Directory == OmtFile.MaterialType);
        var materialBytes = original.AsSpan(checked((int)material.Offset), checked((int)material.Size)).ToArray();
        FirstShape = shape;
        SecondShape = secondShape;
        Canvas = (byte[])artwork.Payload.Clone();
        List<(string Type, int Id, string Name, byte[] Bytes)> records =
        [
            (OmtFile.ShapeType, 7, "same", shape),
            (OmtFile.ShapeType, 7, "same", secondShape),
            (OmtFile.ShapeType, 8, "collision", collisionShape),
            (OmtFile.MaterialType, 10, "surface", materialBytes),
            (OmtFile.CanvasType, 42, "artwork", Canvas)
        ];
        if (duplicateMaterial) records.Add((OmtFile.MaterialType, 10, "ambiguous surface", materialBytes));
        if (duplicateCanvas) records.Add((OmtFile.CanvasType, 42, "ambiguous artwork", Canvas));
        _container = new OmtAssetSourceFixture([.. records]);
    }

    /// <summary>The exact fixture-owned container passed to the browser source.</summary>
    internal string FilePath => _container.FilePath;
    /// <summary>The literal first shape payload before any production preview parsing.</summary>
    internal byte[] FirstShape { get; }
    /// <summary>The duplicate-ID shape whose first source X coordinate is nine.</summary>
    internal byte[] SecondShape { get; }
    /// <summary>The original encoded 3-by-2 color-keyed companion canvas.</summary>
    internal byte[] Canvas { get; }

    /// <summary>Delegates cleanup to the existing fixture's validated owned-directory policy.</summary>
    public void Dispose() => _container.Dispose();
}
