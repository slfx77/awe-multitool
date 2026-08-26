using System.Text.Json;
using Xunit;

namespace AweMultitool.Tests.Helpers;

/// <summary>Structural checks specific to a skinned GLB — where glTF is at its strictest.</summary>
public static class SkinnedGlbAssert
{
    /// <summary>
    /// Asserts the export is a well-formed skinned glTF: it carries a <c>skins</c> array — which the
    /// flattening path never produces — with the expected joints, keeps at least its source node
    /// tree, and gives its geometry <c>JOINTS_0</c>/<c>WEIGHTS_0</c>.
    /// </summary>
    public static void IsSkinned(byte[] glb, string name, int minNodes, int expectedJoints, bool expectAnimation)
    {
        var root = ReadJsonChunk(glb, name);

        Assert.True(root.TryGetProperty("skins", out var skins), $"{name}: no skins — flattened?");
        Assert.True(skins.GetArrayLength() >= 1, $"{name}: skin array is empty.");
        Assert.Equal(expectedJoints, skins[0].GetProperty("joints").GetArrayLength());

        Assert.True(root.TryGetProperty("nodes", out var nodes), $"{name}: no nodes.");
        Assert.True(nodes.GetArrayLength() >= minNodes, $"{name}: node tree was not preserved.");

        var skinned = false;
        foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
        {
            foreach (var primitive in mesh.GetProperty("primitives").EnumerateArray())
            {
                var attributes = primitive.GetProperty("attributes");
                if (attributes.TryGetProperty("JOINTS_0", out _) && attributes.TryGetProperty("WEIGHTS_0", out _))
                {
                    skinned = true;
                }
            }
        }

        Assert.True(skinned, $"{name}: no primitive carried JOINTS_0/WEIGHTS_0.");

        if (expectAnimation)
        {
            Assert.True(root.TryGetProperty("animations", out var animations), $"{name}: no animations.");
            Assert.True(animations.GetArrayLength() >= 1, $"{name}: animation array is empty.");
            Assert.True(
                animations[0].GetProperty("channels").GetArrayLength() >= 1,
                $"{name}: animation has no channels.");
        }
    }

    private static JsonElement ReadJsonChunk(byte[] glb, string name)
    {
        Assert.True(glb.Length > 20, $"{name}: GLB is too short.");
        Assert.Equal(0x46546C67u, BitConverter.ToUInt32(glb, 0)); // 'glTF'

        var chunkLength = BitConverter.ToInt32(glb, 12);
        Assert.Equal(0x4E4F534Au, BitConverter.ToUInt32(glb, 16)); // 'JSON'

        // Parsed into a document that outlives this call by cloning the root element.
        using var json = JsonDocument.Parse(glb.AsMemory(20, chunkLength));
        return json.RootElement.Clone();
    }
}
