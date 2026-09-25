using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Reads frozen synthetic GLBs produced before the independent application writer was retired.</summary>
internal static class LegacyGltfBaseline
{
    private const string CaptureDirectoryVariable = "AWE_CAPTURE_LEGACY_GLTF_BASELINES";
    private static readonly JsonSerializerOptions FingerprintOptions = CreateFingerprintOptions();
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
        var fingerprint = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Document = source,
            source.RequiresLegacyBindExport,
            Disk = disk
        }, FingerprintOptions);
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

    /// <summary>Includes numeric fields and named nonfinite values, sorting object members while preserving list order.</summary>
    /// <returns>The deterministic serialization policy for fixture identities.</returns>
    private static JsonSerializerOptions CreateFingerprintOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(static type =>
        {
            if (type.Kind != JsonTypeInfoKind.Object) return;
            var properties = type.Properties.Where(static property => !property.PropertyType.IsByRefLike)
                .OrderBy(static property => property.Name, StringComparer.Ordinal).ToArray();
            type.Properties.Clear();
            foreach (var property in properties) type.Properties.Add(property);
        });
        return new JsonSerializerOptions
        {
            IncludeFields = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            TypeInfoResolver = resolver
        };
    }
}
