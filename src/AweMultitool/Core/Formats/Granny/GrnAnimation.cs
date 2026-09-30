using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Reads the <c>0x1204</c> animation tracks of a Granny 1 file.</summary>
public static class GrnAnimation
{
    private const int Track = 0x1204;
    private const int HeaderWords = 13;
    private const int PositionCountWord = 6; // u32 at 0x18
    private const int OrientationCountWord = 7; // u32 at 0x1C
    private const int ScaleCountWord = 8; // u32 at 0x20

    /// <summary>Decodes a clip, or returns null when the file carries no animation tracks.</summary>
    public static GrnClip? Decode(GrannyFile grn, string name)
    {
        ArgumentNullException.ThrowIfNull(grn);
        var body = grn.Body;
        if (body is null)
        {
            return null;
        }

        var tracks = new List<GrnBoneCurves>();
        var duration = 0f;
        foreach (var record in body.OfCode(Track))
        {
            var curves = DecodeTrack(record.Payload.Span);
            if (curves is null)
            {
                return null; // a malformed track means the whole clip is untrustworthy
            }

            tracks.Add(curves);
            duration = MathF.Max(duration, curves.LastTime);
        }

        return tracks.Count == 0 ? null : new GrnClip { Name = name, Tracks = tracks, Duration = duration };
    }

    private static GrnBoneCurves? DecodeTrack(ReadOnlySpan<byte> span)
    {
        if (span.Length < HeaderWords * 4)
        {
            return null;
        }

        var kpValue = LittleEndian.U32(span, PositionCountWord * 4);
        var kqValue = LittleEndian.U32(span, OrientationCountWord * 4);
        var ksValue = LittleEndian.U32(span, ScaleCountWord * 4);
        if (kpValue > int.MaxValue || kqValue > int.MaxValue || ksValue > int.MaxValue)
        {
            return null;
        }

        // Header, three knot-time arrays, then vec3/quaternion/mat3 values. Keep this arithmetic
        // wide: corrupt corpus files can put uint-sized counts here, and an overflowing int used to
        // turn them into a seemingly valid short payload before allocation or slicing failed.
        var expected = TrackPayloadLength(kpValue, kqValue, ksValue);
        if (span.Length < expected)
        {
            return null;
        }

        var kp = (int)kpValue;
        var kq = (int)kqValue;
        var ks = (int)ksValue;

        var offset = HeaderWords * 4;
        var positionTimes = ReadFloats(span, ref offset, kp);
        var orientationTimes = ReadFloats(span, ref offset, kq);
        var scaleTimes = ReadFloats(span, ref offset, ks);

        var positions = new Vector3[kp];
        for (var i = 0; i < kp; i++, offset += 12)
        {
            positions[i] = new Vector3(
                LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4), LittleEndian.F32(span, offset + 8));
        }

        var orientations = new Quaternion[kq];
        for (var i = 0; i < kq; i++, offset += 16)
        {
            orientations[i] = new Quaternion(
                LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4),
                LittleEndian.F32(span, offset + 8), LittleEndian.F32(span, offset + 12));
        }

        var scales = new Vector3[ks];
        var scaleShearMatrices = new Matrix4x4[ks];
        for (var i = 0; i < ks; i++, offset += 36)
        {
            // Keep the legacy unsigned magnitudes for inspection, alongside the exact signed matrix.
            var row0 = new Vector3(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4),
                LittleEndian.F32(span, offset + 8));
            var row1 = new Vector3(LittleEndian.F32(span, offset + 12), LittleEndian.F32(span, offset + 16),
                LittleEndian.F32(span, offset + 20));
            var row2 = new Vector3(LittleEndian.F32(span, offset + 24), LittleEndian.F32(span, offset + 28),
                LittleEndian.F32(span, offset + 32));
            scales[i] = new Vector3(row0.Length(), row1.Length(), row2.Length());
            scaleShearMatrices[i] = new Matrix4x4(
                row0.X, row0.Y, row0.Z, 0,
                row1.X, row1.Y, row1.Z, 0,
                row2.X, row2.Y, row2.Z, 0,
                0, 0, 0, 1);
        }

        return new GrnBoneCurves
        {
            ObjectId = LittleEndian.U32(span, 0),
            CurveType = LittleEndian.U32(span, 2 * 4),
            PositionDegree = LittleEndian.U32(span, 3 * 4),
            PositionTimes = positionTimes,
            Positions = positions,
            OrientationDegree = LittleEndian.U32(span, 4 * 4),
            OrientationTimes = orientationTimes,
            Orientations = orientations,
            ScaleTimes = scaleTimes,
            Scales = scales,
            ScaleShearMatrices = scaleShearMatrices,
            // Header word 5 selects the scale/shear degree. Controlled degree-one/two
            // variants were checked against the local Granny 1.2b runtime; retain
            // other values so preparation can disclose unsupported varying curves.
            ScaleShearDegree = LittleEndian.U32(span, 5 * 4)
        };
    }

    /// <summary>Required track bytes, kept wide so valid positive counts cannot wrap an <see cref="int" />.</summary>
    internal static long TrackPayloadLength(uint positionCount, uint orientationCount, uint scaleCount)
    {
        return (HeaderWords + (long)positionCount * 4 + (long)orientationCount * 5 +
                (long)scaleCount * 10) * 4;
    }

    private static float[] ReadFloats(ReadOnlySpan<byte> span, ref int offset, int count)
    {
        var values = new float[count];
        for (var i = 0; i < count; i++, offset += 4)
        {
            values[i] = LittleEndian.F32(span, offset);
        }

        return values;
    }
}
