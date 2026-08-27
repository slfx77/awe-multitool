using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>The three keyframed curves of one bone in a Granny clip, each with its own times.</summary>
public sealed class GrnBoneCurves
{
    public required IReadOnlyList<float> PositionTimes { get; init; }

    public required IReadOnlyList<Vector3> Positions { get; init; }

    public required IReadOnlyList<float> OrientationTimes { get; init; }

    public required IReadOnlyList<Quaternion> Orientations { get; init; }

    public required IReadOnlyList<float> ScaleTimes { get; init; }

    public required IReadOnlyList<Vector3> Scales { get; init; }

    /// <summary>The bind local translation this bone animates around: keyframe zero of the curve.</summary>
    public Vector3 RestPosition => Positions.Count > 0 ? Positions[0] : Vector3.Zero;

    /// <summary>The clip's last keyframe on this bone, across all three curves.</summary>
    public float LastTime => MathF.Max(Last(PositionTimes), MathF.Max(Last(OrientationTimes), Last(ScaleTimes)));

    private static float Last(IReadOnlyList<float> times) => times.Count > 0 ? times[^1] : 0f;
}

/// <summary>
/// A Granny 1 animation clip — one <c>0x1204</c> transform track per skeleton bone, in bone order.
/// </summary>
/// <remarks>
/// The clip carries no duration of its own (the <c>0x120x</c> marker nodes are empty), so it is the
/// largest keyframe time across every track. Track <c>k</c> drives bone <c>k</c> of the file's own
/// embedded skeleton, one to one.
/// </remarks>
public sealed class GrnClip
{
    public required string Name { get; init; }

    public required IReadOnlyList<GrnBoneCurves> Tracks { get; init; }

    public required float Duration { get; init; }
}

/// <summary>Reads the <c>0x1204</c> animation tracks of a Granny 1 file.</summary>
public static class GrnAnimation
{
    private const int Track = 0x1204;
    private const int HeaderWords = 13;
    private const int PositionCountWord = 6;      // u32 at 0x18
    private const int OrientationCountWord = 7;    // u32 at 0x1C
    private const int ScaleCountWord = 8;          // u32 at 0x20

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
                return null;   // a malformed track means the whole clip is untrustworthy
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

        var kp = (int)LittleEndian.U32(span, PositionCountWord * 4);
        var kq = (int)LittleEndian.U32(span, OrientationCountWord * 4);
        var ks = (int)LittleEndian.U32(span, ScaleCountWord * 4);
        if (kp < 0 || kq < 0 || ks < 0)
        {
            return null;
        }

        // header, then the three knot-time arrays, then the three value arrays.
        var expected = (HeaderWords + kp + kq + ks + (kp * 3) + (kq * 4) + (ks * 9)) * 4;
        if (span.Length < expected)
        {
            return null;
        }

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
        for (var i = 0; i < ks; i++, offset += 36)
        {
            // The 3x3 scale-shear, row-major; its per-axis scale is the length of each row.
            var row0 = new Vector3(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4), LittleEndian.F32(span, offset + 8));
            var row1 = new Vector3(LittleEndian.F32(span, offset + 12), LittleEndian.F32(span, offset + 16), LittleEndian.F32(span, offset + 20));
            var row2 = new Vector3(LittleEndian.F32(span, offset + 24), LittleEndian.F32(span, offset + 28), LittleEndian.F32(span, offset + 32));
            scales[i] = new Vector3(row0.Length(), row1.Length(), row2.Length());
        }

        return new GrnBoneCurves
        {
            PositionTimes = positionTimes,
            Positions = positions,
            OrientationTimes = orientationTimes,
            Orientations = orientations,
            ScaleTimes = scaleTimes,
            Scales = scales,
        };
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
