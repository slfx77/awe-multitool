using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Reads legacy matrix sidecar accessors directly from an already admitted embedded GLB buffer.</summary>
internal sealed class AweGlbMatrixAccessorReader
{
    private const long MaximumDecodedBytes = 128L * 1024 * 1024;
    private readonly JsonElement _root;
    private readonly ReadOnlyMemory<byte> _binary;
    private readonly CancellationToken _cancellationToken;
    private readonly long _maximumDecodedBytes;
    private long _decodedBytes;

    /// <summary>Retains borrowed JSON and binary memory only for this synchronous import operation.</summary>
    /// <param name="root">The matching admitted GLB JSON root.</param>
    /// <param name="completeGlb">Original complete GLB memory, retained by the caller until reading finishes.</param>
    /// <param name="maximumDecodedBytes">Optional stricter admission budget, never exceeding the production 128 MiB maximum.</param>
    /// <param name="cancellationToken">Cancellation during key copying and before immutable ownership transfers.</param>
    internal AweGlbMatrixAccessorReader(JsonElement root, ReadOnlyMemory<byte> completeGlb,
        long maximumDecodedBytes = MaximumDecodedBytes, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumDecodedBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumDecodedBytes, MaximumDecodedBytes);
        _root = root;
        _cancellationToken = cancellationToken;
        _maximumDecodedBytes = maximumDecodedBytes;
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = completeGlb.Span;
        if (bytes.Length < 28 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x46546c67 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != bytes.Length ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[16..]) != 0x4e4f534a)
            throw Invalid("matrix accessors require a complete glTF 2.0 GLB");
        var jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
        if ((jsonLength & 3) != 0 || jsonLength > bytes.Length - 28) throw Invalid("invalid GLB JSON chunk length");
        var offset = 20 + (int)jsonLength;
        var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[(offset + 4)..]) != 0x004e4942 ||
            (length & 3) != 0 || length != bytes.Length - offset - 8)
            throw Invalid("matrix accessors require one exact embedded BIN chunk");
        _binary = completeGlb.Slice(offset + 8, (int)length);
    }

    /// <summary>Checks both accessor layouts and aggregate copied-memory cost before allocating keys.</summary>
    /// <remarks>The budget includes temporary arrays and the immutable track's copies. No matrices are reduced to TRS.</remarks>
    internal SceneMatrixTrack Read(int node, int input, int output, SceneMatrixInterpolation interpolation,
        float curveDurationSeconds = 0)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        var timesLayout = Layout(input, "SCALAR", sizeof(float));
        var matrixLayout = Layout(output, "MAT4", 16 * sizeof(float));
        if (timesLayout.Count != matrixLayout.Count) throw Invalid("matrix input and output counts differ");
        var bytes = (long)timesLayout.Count * (sizeof(float) + 16 * sizeof(float)) * 2;
        if (bytes > _maximumDecodedBytes - _decodedBytes) throw Invalid("matrix animation exceeds its decoded budget (at most 128 MiB)");
        _decodedBytes += bytes;
        var times = new float[timesLayout.Count];
        var matrices = new Matrix4x4[timesLayout.Count];
        var previous = float.NegativeInfinity;
        for (var index = 0; index < times.Length; index++)
        {
            if ((index & 255) == 0) _cancellationToken.ThrowIfCancellationRequested();
            var time = Float(_binary.Span[(timesLayout.Offset + index * timesLayout.Stride)..]);
            if (time < previous) throw Invalid("matrix times must be finite and nondecreasing");
            previous = time;
            times[index] = time;
            matrices[index] = Matrix(_binary.Span.Slice(matrixLayout.Offset + index * matrixLayout.Stride, 64));
        }
        _cancellationToken.ThrowIfCancellationRequested();
        var track = new SceneMatrixTrack(node, times, matrices, interpolation, curveDurationSeconds);
        _cancellationToken.ThrowIfCancellationRequested();
        return track;
    }

    /// <summary>Resolves a FLOAT accessor with checked byte offsets and optional legal stride inside buffer zero.</summary>
    private (int Offset, int Count, int Stride) Layout(int index, string shape, int elementSize)
    {
        var accessor = Element(_root, "accessors", index);
        if (accessor.TryGetProperty("sparse", out _))
            throw new NotSupportedException("Sparse AWE matrix animation accessors are not supported.");
        if (Integer(accessor, "componentType") != 5126 ||
            !accessor.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != shape)
            throw Invalid($"matrix sidecar accessor {index} must be FLOAT {shape}");
        if (accessor.TryGetProperty("normalized", out var normalized) && normalized.ValueKind != JsonValueKind.False)
            throw Invalid("FLOAT matrix sidecar accessors cannot be normalized");
        var count = Integer(accessor, "count");
        if (count == 0) throw Invalid("matrix sidecar accessors must contain keys");
        var view = Element(_root, "bufferViews", Integer(accessor, "bufferView"));
        var buffer = Element(_root, "buffers", Integer(view, "buffer"));
        if (Integer(view, "buffer") != 0 || buffer.TryGetProperty("uri", out _))
            throw new NotSupportedException("AWE matrix animation accessors require embedded BIN buffer zero; URI buffers are not supported.");
        var bufferLength = Integer(buffer, "byteLength");
        if (bufferLength > _binary.Length || _binary.Length - bufferLength > 3)
            throw Invalid("matrix buffer length disagrees with the embedded BIN chunk");
        var viewOffset = Integer(view, "byteOffset", optional: true);
        var viewLength = Integer(view, "byteLength");
        var accessorOffset = Integer(accessor, "byteOffset", optional: true);
        var stride = view.TryGetProperty("byteStride", out _) ? Integer(view, "byteStride") : elementSize;
        if (stride < elementSize || stride > 252 || stride % 4 != 0 || accessorOffset % 4 != 0 || viewOffset % 4 != 0)
            throw Invalid("matrix accessor offsets and stride must be aligned and contain complete FLOAT elements");
        var end = (long)accessorOffset + (long)(count - 1) * stride + elementSize;
        if (viewOffset > bufferLength || viewLength > bufferLength - viewOffset || end > viewLength)
            throw Invalid("matrix accessor exceeds its declared buffer view");
        return (checked(viewOffset + accessorOffset), count, stride);
    }

    /// <summary>Reads a nonnegative 32-bit field without accepting fractional, absent, or out-of-range values.</summary>
    private static int Integer(JsonElement owner, string name, bool optional = false)
    {
        if (!owner.TryGetProperty(name, out var value))
        {
            if (optional) return 0;
            throw Invalid($"matrix accessor is missing {name}");
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result) || result < 0)
            throw Invalid($"matrix accessor {name} must be a nonnegative integer");
        return result;
    }

    /// <summary>Returns one exact indexed schema object, rejecting missing or invented references.</summary>
    private static JsonElement Element(JsonElement root, string name, int index)
    {
        if (!root.TryGetProperty(name, out var values) || values.ValueKind != JsonValueKind.Array ||
            (uint)index >= (uint)values.GetArrayLength() || values[index].ValueKind != JsonValueKind.Object)
            throw Invalid($"matrix accessor has an invalid {name} index {index}");
        return values[index];
    }

    /// <summary>Reads one finite little-endian component without depending on host byte order.</summary>
    private static float Float(ReadOnlySpan<byte> bytes)
    {
        var value = BinaryPrimitives.ReadSingleLittleEndian(bytes);
        if (!float.IsFinite(value)) throw Invalid("matrix animation contains a nonfinite component");
        return value;
    }

    /// <summary>Preserves the writer's complete row-vector matrix, including shear and signed or zero scale.</summary>
    private static Matrix4x4 Matrix(ReadOnlySpan<byte> bytes)
    {
        var matrix = new Matrix4x4(
            Float(bytes), Float(bytes[4..]), Float(bytes[8..]), Float(bytes[12..]),
            Float(bytes[16..]), Float(bytes[20..]), Float(bytes[24..]), Float(bytes[28..]),
            Float(bytes[32..]), Float(bytes[36..]), Float(bytes[40..]), Float(bytes[44..]),
            Float(bytes[48..]), Float(bytes[52..]), Float(bytes[56..]), Float(bytes[60..]));
        if (MathF.Abs(matrix.M14) > 1e-6f || MathF.Abs(matrix.M24) > 1e-6f ||
            MathF.Abs(matrix.M34) > 1e-6f || MathF.Abs(matrix.M44 - 1) > 1e-6f)
            throw Invalid("matrix animation contains a non-affine matrix");
        return matrix;
    }

    /// <summary>Creates a consistent malformed-sidecar diagnostic.</summary>
    private static InvalidDataException Invalid(string detail) => new($"Invalid aweMatrixAnimations: {detail}.");
}
