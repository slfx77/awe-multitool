using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Reads frozen synthetic GLBs produced before the independent application writer was retired.</summary>
internal static class LegacyGltfBaseline
{
    private const string CaptureDirectoryVariable = "AWE_CAPTURE_LEGACY_GLTF_BASELINES";
    private static readonly object CaptureLock = new();

    /// <summary>Identifies an exact prepared fixture and route without running the current writer for its expected output.</summary>
    /// <remarks>
    /// Capture is a temporary migration operation requiring an explicitly designated absolute directory. The callback
    /// must still invoke the original writer, and output carrying the shared writer's source marker cannot be captured.
    /// Normal test runs only read checked-in baselines and fail when a fixture changes or its baseline is missing.
    /// </remarks>
    /// <param name="source">The complete public prepared document used by the former independent writer.</param>
    /// <param name="disk">Whether the expected output used the disk export route instead of browser serialization.</param>
    /// <param name="capture">The original export callback, invoked only during explicitly enabled capture.</param>
    /// <returns>The frozen GLB bytes, independent of the current production exporter.</returns>
    internal static byte[] Read(LegacyModelDocument source, bool disk, Func<byte[]> capture)
    {
        var token = TestContext.Current.CancellationToken;
        token.ThrowIfCancellationRequested();
        var fingerprint = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["Disk"] = disk,
            ["Document"] = Snapshot(source, token),
            ["RequiresLegacyBindExport"] = source.RequiresLegacyBindExport
        }.ToJsonString());
        var filename = Convert.ToHexStringLower(SHA256.HashData(fingerprint)) + ".glb";
        var captureDirectory = Environment.GetEnvironmentVariable(CaptureDirectoryVariable);
        if (string.IsNullOrEmpty(captureDirectory))
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "LegacyGltf", filename);
            if (!File.Exists(path))
                throw new FileNotFoundException("The exact prepared fixture has no frozen legacy GLB baseline.", path);
            return File.ReadAllBytes(path);
        }

        if (!Path.IsPathFullyQualified(captureDirectory))
            throw new InvalidOperationException(CaptureDirectoryVariable + " must designate an absolute capture directory.");
        var bytes = capture();
        Assert.Null(ModelRoot.ParseGLB(bytes).Extras?["multitoolSceneSource"]);
        token.ThrowIfCancellationRequested();
        lock (CaptureLock)
        {
            var path = Path.Combine(captureDirectory, filename);
            Directory.CreateDirectory(captureDirectory);
            if (File.Exists(path)) Assert.Equal(File.ReadAllBytes(path), bytes);
            else File.WriteAllBytes(path, bytes);
        }
        return bytes;
    }

    /// <summary>Visits actual values only, retaining floating-point bits and list order without inspecting unused element types.</summary>
    /// <param name="value">A value in the acyclic prepared fixture.</param>
    /// <param name="token">Cancels traversal between values.</param>
    /// <returns>Owned JSON with public readable properties and fields in ordinal name order.</returns>
    private static JsonNode? Snapshot(object? value, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        switch (value)
        {
            case null: return null;
            case string text: return JsonValue.Create(text);
            case char character: return JsonValue.Create(character.ToString());
            case bool boolean: return JsonValue.Create(boolean);
            case byte number: return JsonValue.Create(number);
            case sbyte number: return JsonValue.Create(number);
            case short number: return JsonValue.Create(number);
            case ushort number: return JsonValue.Create(number);
            case int number: return JsonValue.Create(number);
            case uint number: return JsonValue.Create(number);
            case long number: return JsonValue.Create(number);
            case ulong number: return JsonValue.Create(number);
            case decimal number: return JsonValue.Create(number);
            case float number:
                return new JsonObject
                {
                    ["float32Bits"] = BitConverter.SingleToUInt32Bits(number).ToString("X8", CultureInfo.InvariantCulture)
                };
            case double number:
                return new JsonObject
                {
                    ["float64Bits"] = BitConverter.DoubleToUInt64Bits(number).ToString("X16", CultureInfo.InvariantCulture)
                };
            case Enum enumeration: return JsonValue.Create(enumeration.ToString());
            case byte[] bytes: return JsonValue.Create(Convert.ToBase64String(bytes));
            case ReadOnlyMemory<byte> bytes: return JsonValue.Create(Convert.ToBase64String(bytes.Span));
            case Memory<byte> bytes: return JsonValue.Create(Convert.ToBase64String(bytes.Span));
            case IEnumerable values:
                var array = new JsonArray();
                foreach (var item in values) array.Add(Snapshot(item, token));
                return array;
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var type = value.GetType();
        var members = type.GetProperties(flags)
            .Where(static property => property.GetMethod?.IsPublic == true &&
                property.GetIndexParameters().Length == 0 && !property.PropertyType.IsByRefLike && !property.PropertyType.IsByRef)
            .Select(property => (property.Name, Value: property.GetValue(value)))
            .Concat(type.GetFields(flags).Where(static field => !field.FieldType.IsByRefLike && !field.FieldType.IsByRef)
                .Select(field => (field.Name, Value: field.GetValue(value))))
            .OrderBy(static member => member.Name, StringComparer.Ordinal);
        var result = new JsonObject();
        foreach (var member in members)
        {
            result.Add(member.Name, Snapshot(member.Value, token));
        }
        return result;
    }
}
