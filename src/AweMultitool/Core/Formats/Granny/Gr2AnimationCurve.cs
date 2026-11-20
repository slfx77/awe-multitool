using System.Buffers.Binary;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>One validated, uncompressed Granny 2 transform curve.</summary>
/// <remarks>
///     The degree-one and degree-two evaluation routines adapt CarbonEngineJS <c>format-gr2</c>,
///     <c>src/core/curves.js</c>, retrieved at commit
///     <c>c88e9c63016b30cb021e7f204ba7af6f6f58b2d7</c>.
///     MIT License
///     Copyright (c) 2026 cppctamber / CarbonEngineJS contributors
///     Permission is hereby granted, free of charge, to any person obtaining a copy of this software
///     and associated documentation files (the "Software"), to deal in the Software without
///     restriction, including without limitation the rights to use, copy, modify, merge, publish,
///     distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
///     Software is furnished to do so, subject to the following conditions:
///     The above copyright notice and this permission notice shall be included in all copies or
///     substantial portions of the Software.
///     THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING
///     BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
///     NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
///     DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
///     OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
/// </remarks>
internal sealed class Gr2AnimationCurve
{
    private readonly float[] controls;
    private readonly float[] knots;

    private Gr2AnimationCurve(
        string source, int degree, int dimension, float[] knots, float[] controls)
    {
        this.Source = source;
        Degree = degree;
        Dimension = dimension;
        this.knots = knots;
        this.controls = controls;
    }

    public int Degree { get; }

    public int Dimension { get; }

    public int KnotCount => knots.Length;

    public bool IsEmpty => knots.Length == 0;

    /// <summary>The source file and semantic component path retained for binding diagnostics.</summary>
    public string Source { get; }

    /// <summary>The curve's authored knot times, exposed without mutable array access.</summary>
    public ReadOnlySpan<float> Knots => knots;

    /// <summary>
    ///     The authored controls flattened as <see cref="KnotCount" /> vectors of
    ///     <see cref="Dimension" /> floats, exposed without mutable array access.
    /// </summary>
    public ReadOnlySpan<float> Controls => controls;

    /// <summary>Reads the raw-float curve schema used by Granny 2 transform tracks.</summary>
    public static Gr2AnimationCurve Read(
        Gr2Object value, int dimension, string? semanticPath = null, Gr2AnimationReadBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (dimension is not (3 or 4 or 9))
        {
            throw new ArgumentOutOfRangeException(
                nameof(dimension), dimension, "A transform curve dimension must be 3, 4, or 9.");
        }

        RequireCurveSchema(value, semanticPath);
        var degree = value["Degree"].ReadInt32();
        if (degree is < 0 or > 2)
        {
            throw Invalid(value, semanticPath, $"has unsupported degree {degree}");
        }

        var knots = ReadFloatArray(value["Knots"], semanticPath, budget);
        var controls = ReadFloatArray(value["Controls"], semanticPath, budget);
        if (controls.Length % dimension != 0 || controls.Length / dimension != knots.Length)
        {
            throw Invalid(
                value,
                semanticPath,
                $"has {knots.Length} knots and {controls.Length} controls for dimension " +
                $"{dimension}");
        }

        ValidateKnots(value, semanticPath, knots);
        ValidateControls(value, semanticPath, controls);
        return new Gr2AnimationCurve(
            $"{value.Tree.File.Container.Name}: {Location(value, semanticPath)}",
            degree,
            dimension,
            knots,
            controls);
    }

    /// <summary>
    ///     Evaluates the curve, returning false without changing <paramref name="destination" /> when
    ///     the curve is empty.
    /// </summary>
    /// <param name="time">The animation time to evaluate.</param>
    /// <param name="destination">At least <see cref="Dimension" /> output elements.</param>
    /// <param name="cycle">Whether control selection wraps across the animation boundary.</param>
    /// <param name="duration">
    ///     The owning animation duration, or zero to use the final knot as the duration.
    /// </param>
    public bool TryEvaluate(
        float time, Span<float> destination, bool cycle = false, float duration = 0)
    {
        if (destination.Length < Dimension)
        {
            throw new ArgumentException(
                $"The destination must contain at least {Dimension} elements.",
                nameof(destination));
        }

        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time), time, "Time must be finite.");
        }

        if (!float.IsFinite(duration) || duration < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(duration), duration, "Duration must be finite and non-negative.");
        }

        if (IsEmpty)
        {
            return false;
        }

        var knot = FindKnotIndex(time);
        if (Degree == 0 || knots.Length == 1)
        {
            CopyControl(destination, knot);
            return true;
        }

        var effectiveDuration = duration > 0 ? duration : knots[^1];
        if (cycle && effectiveDuration <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(duration), duration, "A cycling curve requires a positive duration.");
        }

        if (Degree == 1)
        {
            EvaluateLinear(time, cycle, effectiveDuration, knot, destination);
        }
        else
        {
            EvaluateQuadratic(time, cycle, effectiveDuration, knot, destination);
        }

        return true;
    }

    private static void RequireCurveSchema(Gr2Object value, string? semanticPath)
    {
        var members = value.Type.Members;
        if (value.Type.Size != 20 || members.Count != 3 ||
            !IsMember(members[0], "Degree", Gr2MemberType.Int32, 0, 4) ||
            !IsMember(members[1], "Knots", Gr2MemberType.ReferenceToArray, 4, 8) ||
            !IsMember(members[2], "Controls", Gr2MemberType.ReferenceToArray, 12, 8))
        {
            throw Invalid(
                value,
                semanticPath,
                "does not have the exact Degree/Knots/Controls raw-float curve schema");
        }
    }

    private static bool IsMember(
        Gr2TypeMember member,
        string name,
        Gr2MemberType type,
        int objectOffset,
        int size)
    {
        return string.Equals(member.Name, name, StringComparison.Ordinal) &&
               member.Type == type &&
               member.ArrayWidth == 0 &&
               member.ElementCount == 1 &&
               member.ObjectOffset == objectOffset &&
               member.Size == size;
    }

    private static float[] ReadFloatArray(Gr2ObjectMember member, string? semanticPath, Gr2AnimationReadBudget? budget)
    {
        Gr2ObjectList values;
        try
        {
            values = member.ReadObjects();
        }
        catch (InvalidDataException error)
        {
            throw InvalidArray(
                member.Owner,
                semanticPath,
                member.Definition.Name ?? "<unnamed>",
                error);
        }

        var elementType = values.ElementType;
        if (values.IsPointerArray || elementType is null || elementType.Size != sizeof(float) ||
            elementType.Members.Count != 1 ||
            !IsScalarReal32(elementType.Members[0]))
        {
            throw Invalid(
                member.Owner,
                semanticPath,
                $"member '{member.Definition.Name}' is not an array of scalar Real32 values");
        }

        budget?.ReserveFloats(values.Count);
        var result = new float[values.Count];
        var bytes = values.ReadRaw().Span;
        for (var index = 0; index < result.Length; index++)
        {
            if ((index & 4095) == 0) budget?.CheckCancellation();
            result[index] = BinaryPrimitives.ReadSingleLittleEndian(
                bytes.Slice(index * sizeof(float), sizeof(float)));
        }

        return result;
    }

    private static bool IsScalarReal32(Gr2TypeMember member)
    {
        return member.Type == Gr2MemberType.Real32 &&
               member.ArrayWidth == 0 &&
               member.ElementCount == 1 &&
               member.ObjectOffset == 0 &&
               member.Size == sizeof(float);
    }

    private static void ValidateKnots(
        Gr2Object value, string? semanticPath, ReadOnlySpan<float> values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (!float.IsFinite(values[index]))
            {
                throw Invalid(
                    value,
                    semanticPath,
                    $"has a non-finite knot at index {index} ({NonFiniteKind(values[index])})");
            }

            if (index > 0 && values[index] < values[index - 1])
            {
                throw Invalid(
                    value,
                    semanticPath,
                    $"has descending knots at indices {index - 1} and {index}");
            }
        }
    }

    private static void ValidateControls(
        Gr2Object value, string? semanticPath, ReadOnlySpan<float> values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (!float.IsFinite(values[index]))
            {
                throw Invalid(
                    value,
                    semanticPath,
                    $"has a non-finite control at index {index} ({NonFiniteKind(values[index])})");
            }
        }
    }

    private int FindKnotIndex(float time)
    {
        var low = 0;
        var high = knots.Length - 1;
        while (low < high)
        {
            var middle = (low + high) >> 1;
            if (knots[middle] > time)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    private void CopyControl(Span<float> destination, int control)
    {
        controls.AsSpan(control * Dimension, Dimension).CopyTo(destination);
    }

    private void EvaluateLinear(
        float time, bool cycle, float duration, int knot, Span<float> destination)
    {
        var count = knots.Length;
        var knot0 = knot == 0 ? 0 : knot - 1;
        if (cycle)
        {
            knot0 = (knot + count - 1) % count;
        }

        double start = knots[knot0];
        double end = knots[knot];
        double localTime = time;
        if (cycle && end < start)
        {
            end += duration;
        }

        if (cycle && localTime < start)
        {
            localTime += duration;
        }

        var ratio = end > start ? (localTime - start) / (end - start) : 0;
        var control0 = knot0 * Dimension;
        var control1 = knot * Dimension;
        for (var index = 0; index < Dimension; index++)
        {
            StoreFinite(
                destination,
                index,
                controls[control0 + index] * (1 - ratio) +
                controls[control1 + index] * ratio);
        }
    }

    private void EvaluateQuadratic(
        float time, bool cycle, float duration, int knot, Span<float> destination)
    {
        var count = knots.Length;
        var knot2 = knot == 0 ? 0 : Math.Max(0, knot - 2);
        var knot1 = knot == 0 ? 0 : knot - 1;
        if (cycle)
        {
            knot2 = (knot + count - 2) % count;
            knot1 = (knot + count - 1) % count;
        }

        double time2 = knots[knot2];
        double time1 = knots[knot1];
        double knotTime = knots[knot];
        double nextTime = knots[(knot + 1) % count];
        double localTime = time;

        if (time2 > knotTime)
        {
            knotTime += duration;
            nextTime += duration;
            localTime += duration;
        }

        if (time1 > knotTime)
        {
            knotTime += duration;
            nextTime += duration;
            localTime += duration;
        }

        if (nextTime < knotTime)
        {
            nextTime += duration;
        }

        var delta0 = knotTime - time1;
        var delta1A = knotTime - time2;
        var delta1B = nextTime - time1;
        var level0 = delta0 != 0 ? (localTime - time1) / delta0 : 0;
        var level1A = delta1A != 0 ? (localTime - time2) / delta1A : 0;
        var level1B = delta1B != 0 ? (localTime - time1) / delta1B : 0;

        var coefficient2 = level1A + level0 - level0 * level1A;
        var coefficientCurrent = level0 * level1B;
        var coefficient1 = coefficient2 - coefficientCurrent;
        coefficient2 = 1 - coefficient2;

        var control2 = knot2 * Dimension;
        var control1 = knot1 * Dimension;
        var controlCurrent = knot * Dimension;
        for (var index = 0; index < Dimension; index++)
        {
            StoreFinite(
                destination,
                index,
                coefficient2 * controls[control2 + index] +
                coefficient1 * controls[control1 + index] +
                coefficientCurrent * controls[controlCurrent + index]);
        }
    }

    private void StoreFinite(Span<float> destination, int index, double value)
    {
        var single = (float)value;
        if (!float.IsFinite(single))
        {
            throw new InvalidDataException(
                $"{Source} evaluated to a non-finite value ({NonFiniteKind(single)}).");
        }

        destination[index] = single;
    }

    private static string Location(Gr2Object value, string? semanticPath)
    {
        return semanticPath is null
            ? $"animation curve at {value.Address}"
            : $"{semanticPath} at section {value.Address.Section}, offset 0x{value.Address.Offset:x}";
    }

    private static string NonFiniteKind(float value)
    {
        if (float.IsNaN(value))
        {
            return "NaN";
        }

        return float.IsPositiveInfinity(value) ? "+Infinity" : "-Infinity";
    }

    private static InvalidDataException Invalid(
        Gr2Object value, string? semanticPath, string detail)
    {
        return value.Tree.Invalid($"{Location(value, semanticPath)} {detail}");
    }

    private static InvalidDataException InvalidArray(
        Gr2Object value,
        string? semanticPath,
        string memberName,
        InvalidDataException error)
    {
        var fileName = value.Tree.File.Container.Name;
        var detail = error.Message;
        var prefix = fileName + ": ";
        if (detail.StartsWith(prefix, StringComparison.Ordinal))
        {
            detail = detail[prefix.Length..];
        }

        return new InvalidDataException(
            $"{fileName}: {MemberLocation(value, semanticPath, memberName)}: {detail}",
            error);
    }

    private static string MemberLocation(
        Gr2Object value, string? semanticPath, string memberName)
    {
        return semanticPath is null
            ? $"animation curve member '{memberName}' at {value.Address}"
            : $"{semanticPath}.{memberName} at section {value.Address.Section}, " +
              $"offset 0x{value.Address.Offset:x}";
    }
}
