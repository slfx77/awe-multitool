// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Owns the synthetic controls and finite matrix observations from the local Granny 1.2b runtime.</summary>
/// <remarks>Runtime SHA256 d1b4b5912c7e32d354157a0d510a6af0728e7e3e7665bd637e5387d884c9f4dc.
/// The private DLL and source geometry are not included. Expected rows contain recorded native time rounded
/// to single precision, followed by the nine GetBoneState(0x108) column-presentation values. Samples stop
/// before the containing one-second clip ends; the public default controller's historical hold is not a curve policy.</remarks>
internal static class GrnQuadraticRuntimeFixture
{
    /// <summary>Returns independent source matrices and knots for one controlled layout.</summary>
    /// <param name="name">The captured layout identifier.</param>
    /// <returns>Source-order knots and exact signed row-major controls.</returns>
    internal static (float[] Times, Matrix4x4[] Matrices) Input(string name)
    {
        var a = Matrix4x4.Identity;
        var b = Matrix([2, .125f, .25f, .375f, 3, .5f, .625f, .75f, 4]);
        var c = Matrix([5, -.25f, .5f, -.75f, 6, 1, -1.25f, 1.5f, 7]);
        var d = Matrix([-2, .375f, -.5f, .25f, -3, .875f, .625f, -.75f, 4]);
        return name switch
        {
            "two" => ([0, .3f], [a, c]),
            "three" => ([0, .1f, .3f], [a, b, c]),
            "four" => ([0, .07f, .18f, .3f], [a, b, c, d]),
            "repeated" => ([0, .1f, .1f, .3f], [a, b, c, d]),
            "nonzero" => ([.05f, .15f, .3f], [a, b, c]),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
    }

    /// <summary>Returns the observed maximum absolute component error on this finite fixture, not a general fidelity certificate.</summary>
    /// <param name="name">The captured layout identifier.</param>
    /// <returns>The measured comparison bound through 0.75 source seconds.</returns>
    internal static float MaximumObservedError(string name) => name switch
    {
        "two" => .00000762939453125f,
        "three" => .000003814697265625f,
        "four" => .0000553131103515625f,
        "repeated" => .0000152587890625f,
        "nonzero" => .000011444091796875f,
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    /// <summary>Returns the exact hash of the local private container used by the native readback.</summary>
    /// <param name="name">The captured layout identifier.</param>
    /// <returns>The lowercase SHA256 required by the explicit local parser test.</returns>
    internal static string InputHash(string name) => name switch
    {
        "two" => "99dff6e178c1f7716eb5c4aea010eb8c45e8e8b2c25f0db02b06efe2925e10e9",
        "three" => "09605ff6b6ecfae8cd8e8e9653f3297628089634fe5bc22771eb88b80918eb46",
        "four" => "56bbd8cede517c350916554ffac65246b4eb232bc442acea30606dcae9a78864",
        "repeated" => "7901bb845fed8e59ae4cb31bd1ff8dbb69b374c47883c2a8f5276feb2fa82c5c",
        "nonzero" => "9df69910c085f61ab87f3e112f024ba5aa4605075c57c57968e750075cc7b936",
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    /// <summary>Returns measured matrices without reproducing the sampler's interpolation arithmetic.</summary>
    /// <param name="name">The captured layout identifier.</param>
    /// <returns>Rows containing time followed by nine native matrix components.</returns>
    internal static float[][] Samples(string name) => name switch
    {
        "two" =>
        [
            [-0.0500000007f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.0250000004f, 1.02777779f, -0.00520833302f, -0.00868055504f, -0.00173611101f, 1.03472221f, 0.010416666f, 0.00347222202f, 0.00694444403f, 1.04166663f],
            [0.0500000007f, 1.11111104f, -0.0208333321f, -0.0347222202f, -0.00694444403f, 1.13888896f, 0.0416666679f, 0.0138888881f, 0.0277777761f, 1.16666663f],
            [0.075000003f, 1.25f, -0.046875f, -0.078125f, -0.015625f, 1.31250012f, 0.0937500075f, 0.03125f, 0.0625f, 1.375f],
            [0.100000001f, 1.4444443f, -0.0833333284f, -0.138888881f, -0.0277777743f, 1.55555558f, 0.166666657f, 0.0555555522f, 0.111111104f, 1.66666663f],
            [0.150000006f, 1.99999988f, -0.1875f, -0.3125f, -0.0624999963f, 2.25000024f, 0.37499997f, 0.124999993f, 0.25f, 2.5f],
            [0.200000003f, 2.77777767f, -0.333333343f, -0.555555522f, -0.111111104f, 3.22222257f, 0.666666627f, 0.222222209f, 0.444444418f, 3.66666651f],
            [0.25f, 3.77777767f, -0.520833373f, -0.868055522f, -0.173611119f, 4.47222233f, 1.04166663f, 0.347222239f, 0.694444478f, 5.16666698f],
            [0.300000012f, 5f, -0.75000006f, -1.24999988f, -0.25f, 6.00000048f, 1.5f, 0.5f, 1.00000012f, 7.00000048f],
            [0.349999994f, 6.44444418f, -1.02083337f, -1.7013886f, -0.340277791f, 7.80555582f, 2.04166651f, 0.680555463f, 1.36111116f, 9.16666603f],
            [0.5f, 12.1111107f, -2.08333349f, -3.47222185f, -0.694444478f, 14.8888903f, 4.16666651f, 1.38888872f, 2.77777815f, 17.666666f],
            [0.600000024f, 17f, -3.00000048f, -5f, -1f, 21.0000019f, 6f, 1.99999988f, 4.00000048f, 25f],
            [0.75f, 26f, -4.68750095f, -7.81249905f, -1.56250012f, 32.2500038f, 9.375f, 3.12499952f, 6.25000048f, 38.5f],
        ],
        "three" =>
        [
            [-0.0500000007f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.0250000004f, 1.02083337f, 0.0078125f, 0.013020833f, 0.00260416651f, 1.04166663f, 0.015625f, 0.00520833302f, 0.010416666f, 1.0625f],
            [0.0500000007f, 1.08333337f, 0.0312499981f, 0.0520833284f, 0.010416666f, 1.16666663f, 0.0624999963f, 0.0208333321f, 0.0416666642f, 1.25f],
            [0.075000003f, 1.1875f, 0.0703124925f, 0.117187493f, 0.0234375f, 1.375f, 0.140625f, 0.0468749963f, 0.0937499925f, 1.56249988f],
            [0.100000001f, 1.33333337f, 0.125f, 0.208333328f, 0.0416666642f, 1.66666663f, 0.25f, 0.0833333284f, 0.166666657f, 1.99999988f],
            [0.150000006f, 1.8125f, 0.164062515f, 0.27343753f, 0.0546875f, 2.4375f, 0.515625f, 0.171875f, 0.34375003f, 3.0625f],
            [0.200000003f, 2.58333325f, 0.0312500335f, 0.0520834103f, 0.0104166735f, 3.41666651f, 0.8125f, 0.270833343f, 0.541666746f, 4.25000048f],
            [0.25f, 3.64583349f, -0.2734375f, -0.455729127f, -0.0911458433f, 4.60416651f, 1.14062512f, 0.380208373f, 0.760416806f, 5.56250048f],
            [0.300000012f, 5.00000048f, -0.75000006f, -1.25000012f, -0.25000003f, 5.99999952f, 1.50000012f, 0.50000006f, 1.00000024f, 7.00000048f],
            [0.349999994f, 6.64583302f, -1.39843726f, -2.33072877f, -0.466145813f, 7.60416555f, 1.890625f, 0.630208313f, 1.26041687f, 8.56249905f],
            [0.5f, 13.333334f, -4.375f, -7.29166651f, -1.45833325f, 13.666666f, 3.25f, 1.08333325f, 2.16666698f, 13.9999981f],
            [0.600000024f, 19.25f, -7.21874952f, -12.031249f, -2.40624976f, 18.7499981f, 4.3125f, 1.43749988f, 2.87500048f, 18.2499981f],
            [0.75f, 30.3124981f, -12.7734356f, -21.2890606f, -4.2578125f, 27.9374943f, 6.140625f, 2.04687476f, 4.09375048f, 25.5624962f],
        ],
        "four" =>
        [
            [-0.0500000007f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.0250000004f, 1.04960322f, 0.0186011903f, 0.0310019832f, 0.00620039692f, 1.09920633f, 0.0372023806f, 0.0124007938f, 0.0248015877f, 1.14880955f],
            [0.0500000007f, 1.19841266f, 0.0744047612f, 0.124007925f, 0.0248015877f, 1.39682543f, 0.148809507f, 0.0496031754f, 0.0992063507f, 1.59523797f],
            [0.075000003f, 1.44614625f, 0.165081531f, 0.275135845f, 0.055027172f, 1.889328f, 0.333127439f, 0.1110425f, 0.222084984f, 2.33250976f],
            [0.100000001f, 1.78348696f, 0.21376811f, 0.356280148f, 0.0712560266f, 2.46025443f, 0.534255505f, 0.178085193f, 0.356170356f, 3.13702178f],
            [0.150000006f, 2.71343875f, 0.0733695999f, 0.122282602f, 0.0244564991f, 3.66798377f, 0.905632317f, 0.301877469f, 0.603754878f, 4.62252855f],
            [0.200000003f, 3.71859908f, -0.314613372f, -0.518568575f, -0.0967693403f, 4.66304302f, 1.16576076f, 0.38164252f, 0.815368354f, 5.82970905f],
            [0.25f, 2.34631705f, -0.307820022f, -0.442142159f, -0.00335906213f, 2.66576147f, 0.666440427f, 0.137077361f, 0.912175357f, 5.70742655f],
            [0.300000012f, -2f, 0.249999955f, 0.624999881f, 0.37500003f, -2.99999976f, -0.75f, -0.5f, 0.875f, 3.99999928f],
            [0.349999994f, -9.32034683f, 1.35884595f, 2.68285632f, 1.03830755f, -12.3342342f, -3.08355904f, -1.52958894f, 0.703842103f, 0.707429111f],
            [0.5f, -49.1255875f, 7.99154043f, 14.8007164f, 4.73791456f, -62.3478088f, -15.5869522f, -6.97344208f, -0.613518894f, -18.6811523f],
            [0.600000024f, -90.5326004f, 15.1684704f, 27.8328686f, 8.62906265f, -114.0326f, -28.5081482f, -12.5652428f, -2.16166902f, -39.5325966f],
            [0.75f, -174.948318f, 30.066555f, 54.8114471f, 16.6028938f, -219.073318f, -54.7683258f, -23.8967915f, -5.48875713f, -82.6983337f],
        ],
        "repeated" =>
        [
            [-0.0500000007f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.0250000004f, 1.0625f, 0.0234375f, 0.0390625f, 0.0078125f, 1.125f, 0.046875f, 0.015625f, 0.03125f, 1.1875f],
            [0.0500000007f, 1.25f, 0.09375f, 0.15625f, 0.03125f, 1.5f, 0.1875f, 0.0625f, 0.125f, 1.75f],
            [0.075000003f, 1.5625f, 0.2109375f, 0.3515625f, 0.0703125f, 2.125f, 0.421875f, 0.140625f, 0.28125f, 2.6875f],
            [0.100000001f, 2f, 0.37499997f, 0.62499994f, 0.125f, 3f, 0.75f, 0.25f, 0.5f, 4f],
            [0.150000006f, 2.875f, -0.0546875447f, -0.0781250149f, -3.7252903e-09f, 3.75f, 0.93749994f, 0.296875f, 0.71093744f, 5.12499952f],
            [0.200000003f, 2.50000024f, -0.21875006f, -0.31250006f, -1.81142248e-08f, 3.00000024f, 0.75f, 0.187500045f, 0.84374994f, 5.49999952f],
            [0.25f, 0.87500006f, -0.117187522f, -0.0781250075f, 0.124999993f, 0.750000119f, 0.187500015f, -0.0781249776f, 0.89843744f, 5.12499952f],
            [0.300000012f, -2.00000024f, 0.25000006f, 0.625f, 0.37500006f, -3.00000048f, -0.75f, -0.50000006f, 0.87499994f, 3.99999928f],
            [0.349999994f, -6.12499762f, 0.882812262f, 1.79687417f, 0.74999994f, -8.24999905f, -2.06249952f, -1.07812476f, 0.77343756f, 2.12500072f],
            [0.5f, -25.9999943f, 4.37499952f, 8.12499809f, 2.62500024f, -33f, -8.24999905f, -3.74999905f, 4.46187812e-07f, -7.99999714f],
            [0.600000024f, -45.4999886f, 8.03124905f, 14.6874962f, 4.50000095f, -57f, -14.249999f, -6.31249714f, -0.906249166f, -18.4999924f],
            [0.75f, -84.1249771f, 15.5078096f, 28.0468674f, 8.25000095f, -104.25f, -26.0624981f, -11.3281193f, -2.85156035f, -39.8749847f],
        ],
        "nonzero" =>
        [
            [-0.0500000007f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.0250000004f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.0500000007f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f],
            [0.075000003f, 1.02499998f, 0.00937500037f, 0.015625f, 0.00312500005f, 1.04999995f, 0.0187500007f, 0.00625000009f, 0.0125000002f, 1.07500005f],
            [0.100000001f, 1.10000002f, 0.0374999978f, 0.0624999963f, 0.0124999993f, 1.19999993f, 0.0749999955f, 0.0249999985f, 0.049999997f, 1.29999995f],
            [0.150000006f, 1.4000001f, 0.150000006f, 0.25f, 0.0500000007f, 1.79999995f, 0.300000012f, 0.100000001f, 0.199999988f, 2.20000005f],
            [0.200000003f, 2.06666684f, 0.150000021f, 0.25f, 0.0500000007f, 2.79999995f, 0.633333266f, 0.211111113f, 0.422222167f, 3.53333282f],
            [0.25f, 3.26666689f, -0.149999872f, -0.249999866f, -0.0499999858f, 4.19999981f, 1.0333333f, 0.344444454f, 0.688888788f, 5.13333273f],
            [0.300000012f, 5.00000095f, -0.74999994f, -1.24999988f, -0.25000003f, 6f, 1.5f, 0.50000006f, 0.999999881f, 6.99999952f],
            [0.349999994f, 7.26666784f, -1.6499995f, -2.74999928f, -0.550000012f, 8.19999886f, 2.03333306f, 0.677777767f, 1.3555553f, 9.1333313f],
            [0.5f, 17.2666702f, -6.14999866f, -10.249999f, -2.05000019f, 17.1999969f, 4.0333333f, 1.34444463f, 2.68888855f, 17.1333313f],
            [0.600000024f, 26.600008f, -10.6499977f, -17.7499981f, -3.55000067f, 25.1999969f, 5.69999933f, 1.90000021f, 3.79999948f, 23.7999954f],
            [0.75f, 44.6000099f, -19.6499958f, -32.7499962f, -6.55000162f, 40.1999931f, 8.69999981f, 2.90000057f, 5.79999971f, 35.7999992f],
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    /// <summary>Encodes owned controls in the actual parser's container layout, with a longer independent RT extent.</summary>
    /// <param name="degree">The authored scale degree.</param>
    /// <param name="times">One knot per matrix control.</param>
    /// <param name="controls">Signed row-major matrix controls.</param>
    /// <returns>A new one-track container with identity RT channels ending at one second.</returns>
    internal static byte[] Container(uint degree, float[] times, Matrix4x4[] controls)
    {
        Assert.Equal(times.Length, controls.Length);
        const int sectionOffset = 0x74;
        const int payloadOffset = sectionOffset + 40;
        var payloadLength = checked((int)GrnAnimation.TrackPayloadLength(2, 2, (uint)controls.Length));
        var bytes = new byte[checked(payloadOffset + payloadLength)];
        U32(bytes, 0x40, 0xca5e0000);
        U32(bytes, 0x44, 1);
        U32(bytes, 0x50, (uint)bytes.Length);
        U32(bytes, 0x60, 0xca5e0103);
        U32(bytes, 0x68, sectionOffset);
        U32(bytes, sectionOffset, 2);
        U32(bytes, sectionOffset + 16, 0xca5e1204);
        U32(bytes, sectionOffset + 20, 40);
        U32(bytes, sectionOffset + 28, 0xca5effff);
        U32(bytes, sectionOffset + 32, (uint)(40 + payloadLength));
        U32(bytes, payloadOffset, 5);
        U32(bytes, payloadOffset + 8, 1);
        U32(bytes, payloadOffset + 20, degree);
        U32(bytes, payloadOffset + 24, 2);
        U32(bytes, payloadOffset + 28, 2);
        U32(bytes, payloadOffset + 32, (uint)controls.Length);
        F32(bytes, payloadOffset + 56, 1);
        F32(bytes, payloadOffset + 64, 1);
        var position = payloadOffset + 52 + 16;
        foreach (var time in times) { F32(bytes, position, time); position += 4; }
        position += 24;
        F32(bytes, position + 12, 1);
        F32(bytes, position + 28, 1);
        position += 32;
        foreach (var matrix in controls)
        {
            ReadOnlySpan<float> values = [matrix.M11, matrix.M12, matrix.M13, matrix.M21, matrix.M22,
                matrix.M23, matrix.M31, matrix.M32, matrix.M33];
            foreach (var value in values) { F32(bytes, position, value); position += 4; }
        }
        Assert.Equal(bytes.Length, position);
        return bytes;
    }

    /// <summary>Embeds all nine signed source components without decomposition.</summary>
    /// <param name="values">The row-major source matrix.</param><returns>A complete affine matrix.</returns>
    internal static Matrix4x4 Matrix(ReadOnlySpan<float> values) => new(values[0], values[1], values[2], 0,
        values[3], values[4], values[5], 0, values[6], values[7], values[8], 0, 0, 0, 0, 1);

    /// <summary>Writes one fixture integer in source byte order.</summary>
    /// <param name="bytes">Owned destination.</param><param name="offset">Field offset.</param><param name="value">Field value.</param>
    private static void U32(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    /// <summary>Writes one fixture single in source byte order.</summary>
    /// <param name="bytes">Owned destination.</param><param name="offset">Field offset.</param><param name="value">Field value.</param>
    private static void F32(byte[] bytes, int offset, float value) => BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset), value);
}
