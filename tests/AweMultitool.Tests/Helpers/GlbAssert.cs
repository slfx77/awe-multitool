using System.Text.Json;
using Xunit;

namespace AweMultitool.Tests.Helpers;

/// <summary>Structural checks on an exported GLB, shared by every export gate.</summary>
public static class GlbAssert
{
    /// <summary>Parses the GLB container and its JSON chunk, so a malformed export fails here.</summary>
    public static void IsValid(byte[] glb, string name)
    {
        Assert.True(glb.Length > 20, $"{name}: GLB is too short.");
        Assert.Equal(0x46546C67u, BitConverter.ToUInt32(glb, 0)); // 'glTF'
        Assert.Equal(2u, BitConverter.ToUInt32(glb, 4));
        Assert.Equal((uint)glb.Length, BitConverter.ToUInt32(glb, 8));

        var chunkLength = BitConverter.ToInt32(glb, 12);
        var chunkType = BitConverter.ToUInt32(glb, 16);
        Assert.Equal(0x4E4F534Au, chunkType); // 'JSON'

        using var json = JsonDocument.Parse(glb.AsMemory(20, chunkLength));
        var root = json.RootElement;

        Assert.True(root.TryGetProperty("meshes", out var meshes), $"{name}: no meshes.");
        Assert.True(meshes.GetArrayLength() > 0, $"{name}: mesh array is empty.");

        // Accessors must declare bounds, which is where in-place normal smoothing usually goes wrong.
        foreach (var accessor in root.GetProperty("accessors").EnumerateArray())
        {
            if (accessor.TryGetProperty("type", out var type) && type.GetString() == "VEC3")
            {
                Assert.True(accessor.TryGetProperty("min", out _), $"{name}: VEC3 accessor without min.");
                Assert.True(accessor.TryGetProperty("max", out _), $"{name}: VEC3 accessor without max.");
            }
        }
    }
}
