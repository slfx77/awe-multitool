// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks strict source preservation and malformed indexed domains independently of legacy preview defaults.</summary>
public sealed class AseStrictParserTests
{
    /// <summary>Unused points, authored UVW and nonunit normal values survive without welding or normalization.</summary>
    [Fact]
    public void StrictSceneRetainsRevisionAndOriginalAttributeDomains()
    {
        var scene = Parse(Scene(Object("same", Mesh(0))));
        var frame = Assert.Single(Assert.Single(scene.Objects).Frames);

        Assert.Equal(200, scene.Revision);
        Assert.Equal("fixture.ASE", scene.SourceFile);
        Assert.Null(scene.SourceIdentity);
        Assert.Equal(4, frame.Vertices.Length);
        Assert.Equal(frame.Vertices[0], frame.Vertices[3]);
        Assert.Equal(new Vector3(.25f, .75f, .5f), frame.SourceTexCoords[0]);
        Assert.Equal(new Vector2(.25f, .25f), frame.TexCoords[0]);
        Assert.Equal(new Vector3(0, 0, 2), Assert.Single(frame.FaceNormals));
        Assert.Equal([2, 0, 1], frame.CornerNormalVertexIndices);
        Assert.Equal(new Vector3(2, 0, 0), frame.CornerNormals[0]);
        Assert.Equal(new Vector3(0, 3, 0), frame.CornerNormals[1]);
        Assert.Equal(new Vector3(0, 0, 4), frame.CornerNormals[2]);
    }

    /// <summary>Strict mode retains object and frame order while the legacy entry point keeps its original tick sorting.</summary>
    [Fact]
    public void StrictFrameOrderDoesNotChangeLegacySorting()
    {
        var text = Scene(Object("same", Mesh(4800) + "\n" + Mesh(0)) + "\n" + Object("same", Mesh(160)));

        var strict = Parse(text);
        var legacy = AseParser.Parse(text);

        Assert.Equal(2, strict.Objects.Count);
        Assert.Equal([4800, 0], strict.Objects[0].Frames.Select(frame => frame.TimeValue));
        Assert.Equal(160, Assert.Single(strict.Objects[1].Frames).TimeValue);
        Assert.Equal([0, 4800], legacy.Objects[0].Frames.Select(frame => frame.TimeValue));
        Assert.Null(legacy.Revision);
    }

    /// <summary>Malformed and nonfinite scalars cannot be replaced with zeros in the strict reader.</summary>
    /// <param name="value">An invalid source coordinate token.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e100")]
    public void StrictNumericReadsRejectInvalidScalars(string value)
    {
        var text = Scene(Object("mesh", Mesh(0))).Replace("*MESH_VERTEX 0 0 0 0", "*MESH_VERTEX 0 " + value + " 0 0", StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => Parse(text));
    }

    /// <summary>Declared vertex, face and texture domains require every indexed entry exactly once.</summary>
    /// <param name="before">The valid source fragment.</param>
    /// <param name="after">The malformed replacement.</param>
    [Theory]
    [InlineData("*MESH_NUMVERTEX 4", "*MESH_NUMVERTEX 5")]
    [InlineData("*MESH_VERTEX 2 0 1 0", "*MESH_VERTEX 1 0 1 0")]
    [InlineData("*MESH_VERTEX 3 0 0 0", "*MESH_VERTEX 4 0 0 0")]
    [InlineData("*MESH_VERTEX 0 0 0 0", "*MESH_VERTEX 0 0 0")]
    [InlineData("*MESH_NUMFACES 1", "*MESH_NUMFACES 2")]
    [InlineData("A: 0 B: 1 C: 2", "A: 0 B: 1")]
    [InlineData("A: 0 B: 1 C: 2", "A: 0 B: bad C: 2")]
    [InlineData("A: 0 B: 1 C: 2", "A: 0 B: 1 C: 4")]
    [InlineData("*MESH_NUMTVERTEX 4", "*MESH_NUMTVERTEX 5")]
    [InlineData("*MESH_TVERT 2 0 1 0", "*MESH_TVERT 0 0 1 0")]
    [InlineData("*MESH_NUMTVFACES 1", "*MESH_NUMTVFACES 2")]
    [InlineData("*MESH_TFACE 0 0 1 2", "*MESH_TFACE 0 0 1 4")]
    [InlineData("*TIMEVALUE 0", "*TIMEVALUE invalid")]
    [InlineData("*TIMEVALUE 0", "")]
    public void StrictIndexedDomainsRejectLossyFallbacks(string before, string after) =>
        AssertMalformedMeshReplacement(before, after);

    /// <summary>Authored normal blocks cannot vanish after incomplete, duplicate or unrelated vertex declarations.</summary>
    /// <param name="before">The valid normal record.</param>
    /// <param name="after">The malformed replacement.</param>
    [Theory]
    [InlineData("*MESH_VERTEXNORMAL 1 0 0 4", "")]
    [InlineData("*MESH_VERTEXNORMAL 1 0 0 4", "*MESH_VERTEXNORMAL 0 0 0 4")]
    [InlineData("*MESH_VERTEXNORMAL 1 0 0 4", "*MESH_VERTEXNORMAL 3 0 0 4")]
    [InlineData("*MESH_FACENORMAL 0 0 0 2", "*MESH_FACENORMAL 1 0 0 2")]
    public void StrictNormalsRejectIncompleteOrForeignCornerDomains(string before, string after) =>
        AssertMalformedMeshReplacement(before, after);

    /// <summary>Material counts and references are validated instead of relying on list-order fallback.</summary>
    /// <param name="before">The valid declaration.</param>
    /// <param name="after">The malformed replacement.</param>
    [Theory]
    [InlineData("*MATERIAL_COUNT 1", "*MATERIAL_COUNT 2")]
    [InlineData("*MATERIAL_COUNT 1", "*MATERIAL_COUNT bad")]
    [InlineData("*MATERIAL_REF 0", "*MATERIAL_REF 1")]
    public void StrictMaterialDomainsRejectMissingOrForeignSlots(string before, string after) =>
        AssertMalformedMeshReplacement(before, after);

    /// <summary>A plain material is worn by every face whatever its id, which the face keeps; only a multi-material bounds the id.</summary>
    [Fact]
    public void StrictFaceIdsAreBoundedOnlyByMultiMaterialSlots()
    {
        var text = Scene(Object("mesh", Mesh(0)));
        var plain = Parse(text.Replace("*MESH_MTLID 0", "*MESH_MTLID 5", StringComparison.Ordinal));
        var material = Assert.Single(plain.Materials);
        var face = Assert.Single(Assert.Single(Assert.Single(plain.Objects).Frames).Faces);

        Assert.Equal(5, face.MaterialId);
        Assert.Same(material, material.Resolve(face.MaterialId));

        var multi = text.Replace("*MATERIAL_NAME \"material\"", "*MATERIAL_NAME \"material\" *NUMSUBMTLS 2 " +
            "*SUBMATERIAL 0 { *MATERIAL_NAME \"first\" } *SUBMATERIAL 1 { *MATERIAL_NAME \"second\" }", StringComparison.Ordinal);
        var second = Parse(multi.Replace("*MESH_MTLID 0", "*MESH_MTLID 1", StringComparison.Ordinal));
        Assert.Equal("second", Assert.Single(second.Materials).Resolve(1).Name);
        Assert.Throws<InvalidDataException>(() => Parse(multi.Replace("*MESH_MTLID 0", "*MESH_MTLID 2", StringComparison.Ordinal)));
    }

    /// <summary>A smoothing list may end with one separator, as group 32 is written in two shipped meshes.</summary>
    /// <param name="groups">The authored smoothing list.</param>
    [Theory]
    [InlineData("32,")]
    [InlineData("1,32,")]
    [InlineData("1,32")]
    public void StrictSmoothingListAcceptsOneTrailingSeparator(string groups) =>
        Assert.Single(Parse(Scene(Object("mesh", Mesh(0))).Replace("*MESH_SMOOTHING 1,2", "*MESH_SMOOTHING " + groups,
            StringComparison.Ordinal)).Objects);

    /// <summary>Any other empty or negative smoothing group still fails strictly.</summary>
    /// <param name="groups">The malformed smoothing list.</param>
    [Theory]
    [InlineData(",")]
    [InlineData("32,,")]
    [InlineData("1,,32")]
    [InlineData(",32")]
    [InlineData("-1")]
    public void StrictSmoothingListRejectsOtherEmptyOrNegativeGroups(string groups) =>
        AssertMalformedMeshReplacement("*MESH_SMOOTHING 1,2", "*MESH_SMOOTHING " + groups);

    /// <summary>Replaces a declared source fragment and requires strict parsing to report malformed data.</summary>
    /// <param name="before">The complete valid fixture fragment to replace.</param>
    /// <param name="after">The malformed replacement from the theory's source-domain case.</param>
    private static void AssertMalformedMeshReplacement(string before, string after)
    {
        var text = Scene(Object("mesh", Mesh(0))).Replace(before, after, StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => Parse(text));
    }

    /// <summary>Dense submaterials retain their identities, while sparse authored order is explicitly unsupported.</summary>
    [Fact]
    public void StrictSubmaterialsRequireCompleteDenseAuthoredOrder()
    {
        const string source = """
            *3DSMAX_ASCIIEXPORT 200
            *MATERIAL_LIST {
                *MATERIAL_COUNT 1
                *MATERIAL 0 {
                    *NUMSUBMTLS 2
                    *SUBMATERIAL 0 { *MATERIAL_NAME "first" }
                    *SUBMATERIAL 1 { *MATERIAL_NAME "second" }
                }
            }
            """;
        var scene = Parse(source);

        Assert.Equal(["first", "second"], Assert.Single(scene.Materials).SubMaterials.Select(material => material.Name));
        Assert.Throws<InvalidDataException>(() => Parse(source.Replace("*NUMSUBMTLS 2", "*NUMSUBMTLS 3", StringComparison.Ordinal)));
        Assert.Throws<InvalidDataException>(() => Parse(source.Replace("*SUBMATERIAL 1", "*SUBMATERIAL 0", StringComparison.Ordinal)));
        Assert.Throws<NotSupportedException>(() => Parse(source.Replace("*SUBMATERIAL 0", "*SUBMATERIAL 1", StringComparison.Ordinal)));
    }

    /// <summary>Braces inside unknown quoted payloads stay data, while incomplete strings or blocks fail strictly.</summary>
    [Fact]
    public void StrictUnknownSyntaxRemainsBalancedAndBounded()
    {
        var valid = "*3DSMAX_ASCIIEXPORT 200\n*UNINTERPRETED \"{ literal }\" { *NESTED \"} {\" }\n";
        Assert.Empty(Parse(valid).Objects);
        Assert.Throws<InvalidDataException>(() => Parse(valid[..^2]));
        Assert.Throws<InvalidDataException>(() => Parse("*3DSMAX_ASCIIEXPORT 200\n*COMMENT \"unfinished"));
        Assert.Throws<InvalidDataException>(() => Parse("*3DSMAX_ASCIIEXPORT 200\n*COMMENT \"" + new string('x', 1024 * 1024 + 1) + "\""));
        Assert.Throws<InvalidDataException>(() => Parse("*3DSMAX_ASCIIEXPORT 200\n*UNKNOWN " + new string('{', 129) + new string('}', 129)));
    }

    /// <summary>Only revision 200 is admitted; a canceled caller cannot start scanning otherwise valid text.</summary>
    [Fact]
    public void StrictRevisionAndCancellationAreExplicit()
    {
        Assert.Throws<NotSupportedException>(() => Parse("*3DSMAX_ASCIIEXPORT 201"));
        Assert.Throws<InvalidDataException>(() => Parse("*3DSMAX_ASCIIEXPORT nope"));
        Assert.Throws<InvalidDataException>(() => Parse("*3DSMAX_ASCIIEXPORTER 200"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var failure = Assert.Throws<OperationCanceledException>(() => AseParser.ParseStrict("*3DSMAX_ASCIIEXPORT 200",
            cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    /// <summary>Legacy parsing continues to supply its established numeric fallback when strict mode is not selected.</summary>
    [Fact]
    public void LegacyNumericFallbackRemainsAvailable()
    {
        var text = Scene(Object("mesh", Mesh(0))).Replace("*MESH_VERTEX 0 0 0 0", "*MESH_VERTEX 0 missing 0 0", StringComparison.Ordinal);

        var scene = AseParser.Parse(text);

        Assert.Equal(Vector3.Zero, Assert.Single(Assert.Single(scene.Objects).Frames).Vertices[0]);
    }

    /// <summary>Runs the strict entry point with the current test's cancellation token.</summary>
    private static AseScene Parse(string text) => AseParser.ParseStrict(text, "fixture", "fixture.ASE", TestContext.Current.CancellationToken);

    /// <summary>Wraps supplied object declarations with one complete standard material domain.</summary>
    private static string Scene(string objects) => """
        *3DSMAX_ASCIIEXPORT 200
        *MATERIAL_LIST {
            *MATERIAL_COUNT 1
            *MATERIAL 0 {
                *MATERIAL_NAME "material"
                *MATERIAL_DIFFUSE 1 1 1
            }
        }
        """ + "\n" + objects;

    /// <summary>Wraps snapshots in a source object while leaving their authored order unchanged.</summary>
    private static string Object(string name, string frames) => "*GEOMOBJECT {\n*NODE_NAME \"" + name + "\"\n*MATERIAL_REF 0\n" + frames + "\n}";

    /// <summary>Creates an asymmetric complete source snapshot with an unused vertex and UVW entry.</summary>
    private static string Mesh(int ticks) => "*MESH {\n*TIMEVALUE " + ticks.ToString(CultureInfo.InvariantCulture) + "\n" + """
        *MESH_NUMVERTEX 4
        *MESH_NUMFACES 1
        *MESH_VERTEX_LIST {
            *MESH_VERTEX 0 0 0 0
            *MESH_VERTEX 1 1 0 0
            *MESH_VERTEX 2 0 1 0
            *MESH_VERTEX 3 0 0 0
        }
        *MESH_FACE_LIST {
            *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_SMOOTHING 1,2 *MESH_MTLID 0
        }
        *MESH_NUMTVERTEX 4
        *MESH_NUMTVFACES 1
        *MESH_TVERTLIST {
            *MESH_TVERT 0 0.25 0.75 0.5
            *MESH_TVERT 1 1 0 0
            *MESH_TVERT 2 0 1 0
            *MESH_TVERT 3 1 1 7
        }
        *MESH_TFACELIST {
            *MESH_TFACE 0 0 1 2
        }
        *MESH_NORMALS {
            *MESH_FACENORMAL 0 0 0 2
            *MESH_VERTEXNORMAL 2 2 0 0
            *MESH_VERTEXNORMAL 0 0 3 0
            *MESH_VERTEXNORMAL 1 0 0 4
        }
        }
        """;
}
