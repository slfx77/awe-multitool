using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Ase;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks portable ASE enumeration, exact donor identity and explicit case ambiguity.</summary>
public sealed class AseFileDiscoveryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("awt-ase-discovery-").FullName;

    /// <summary>Deletes only this test's verified immediate child of the platform temporary directory.</summary>
    public void Dispose()
    {
        var target = Path.GetFullPath(_directory);
        var temporaryRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Assert.True(string.Equals(Path.GetDirectoryName(target), temporaryRoot, comparison) &&
            Path.GetFileName(target).StartsWith("awt-ase-discovery-", StringComparison.Ordinal),
            "The test cleanup target is outside its temporary directory.");

        Directory.Delete(target, true);
        GC.SuppressFinalize(this);
    }

    /// <summary>All extension spellings are found with their original paths; unrelated suffixes and recursion stay explicit.</summary>
    [Fact]
    public void DiscoveryPreservesExactPathsAndSearchDepth()
    {
        var upper = Write("a.ASE", false);
        var lower = Write("B.ase", false);
        var mixed = Write("c.AsE", false);
        Write("ignored.ASE.bak", false);
        var nested = Write(Path.Combine("nested", "d.aSe"), false);

        Assert.Equal(new[] { upper, lower, mixed }, AseFileDiscovery.FindFiles(_directory));
        Assert.Equal(new[] { upper, lower, mixed, nested },
            AseFileDiscovery.FindFiles(_directory, SearchOption.AllDirectories));
    }

    /// <summary>Class-table matching ignores case without rewriting the physical basename or source URI.</summary>
    [Fact]
    public void GroupingAndDonorParsingKeepActualMixedCaseIdentity()
    {
        var rest = Write("BeNnYsToP.aSe", true);
        var animation = Write("bEnNyWaLk.AsE", false);
        var index = new AseCompanionIndex(_directory);
        var character = Assert.Single(index.GroupCharacters());
        Assert.Equal(rest, character.BasePath);
        Assert.Equal(new[] { animation }, character.AnimationPaths);
        Assert.Equal(AseClassTable.Default.ClassFor("bennystop.ASE"), character.ClassName);

        var scene = AseParser.ParseFile(animation);
        var donor = Assert.IsType<AseScene>(index.FindDonor(scene, animation));
        Assert.Equal("BeNnYsToP.aSe", donor.SourceFile);
        Assert.Equal(new Uri(rest).AbsoluteUri, donor.SourceIdentity);
        Assert.Equal(new Uri(animation).AbsoluteUri, scene.SourceIdentity);
        Assert.Same(donor, index.FindDonor(scene, animation));
    }

    /// <summary>Caller case aliases resolve to the admitted spelling for self-exclusion and single-file CLI provenance.</summary>
    [Fact]
    public void SourceAliasesUseTheAdmittedBasenameAndNeverBorrowThemselves()
    {
        var actual = Write("BeNnY.aSe", false);
        // A comment resembles the lightweight surface marker, but the parsed scene has no UVs.
        File.AppendAllText(actual, "\n*COMMENT \"*MESH_TVERT \"\n");
        var alias = Path.Combine(_directory, "BENNY.ASE");
        var index = new AseCompanionIndex(_directory);
        Assert.Equal(actual, index.ResolveSourcePath(alias));
        var scene = AseParser.ParseFile(index.ResolveSourcePath(alias));
        Assert.Equal("BeNnY.aSe", scene.SourceFile);
        Assert.Equal(new Uri(actual).AbsoluteUri, scene.SourceIdentity);
        Assert.Null(index.FindDonor(scene, alias));

        var output = Path.Combine(_directory, "output");
        var input = File.Exists(alias) ? alias : actual;
        Assert.Equal(0, AseCommand.Execute(input, output, false, false, TestContext.Current.CancellationToken));
        var model = ModelRoot.Load(Path.Combine(output, "BeNnY.glb"));
        Assert.Equal(new Uri(actual).AbsoluteUri,
            model.Extras!["multitoolSceneSource"]!["identity"]!.GetValue<string>());
    }

    /// <summary>Case-only companion collisions produce the same diagnostic for either enumeration order.</summary>
    /// <param name="reverse">Whether the physical spelling order is reversed before name admission.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaseOnlyCompanionNamesAreExplicitlyAmbiguous(bool reverse)
    {
        var upper = Path.Combine(_directory, "Benny.ASE");
        var lower = Path.Combine(_directory, "benny.ase");
        var paths = reverse ? new[] { lower, upper } : new[] { upper, lower };
        var error = Assert.Throws<InvalidDataException>(() => AseFileDiscovery.RequireUniqueCompanionNames(paths));
        Assert.Equal($"Ambiguous ASE companion filenames: '{upper}', '{lower}'.", error.Message);
    }

    /// <summary>Case-sensitive filesystems exercise the same ambiguity through real grouping and CLI export.</summary>
    [Fact]
    public void PhysicalCaseCollisionsCannotBecomeCachedOrExportedBindings()
    {
        var upper = Write("Benny.ASE", true);
        var lower = Path.Combine(_directory, "benny.ase");
        if (File.Exists(lower))
        {
            // Case-insensitive filesystems cannot hold this pair; still verify their shared admission contract.
            Assert.Throws<InvalidDataException>(() =>
                AseFileDiscovery.RequireUniqueCompanionNames([upper, lower]));
            return;
        }

        Write("benny.ase", true);
        Assert.Equal(new[] { upper, lower }, AseFileDiscovery.FindFiles(_directory));
        var index = new AseCompanionIndex(_directory);
        var first = Assert.Throws<InvalidDataException>(() => index.GroupCharacters());
        Assert.Equal(first.Message, Assert.Throws<InvalidDataException>(() => index.GroupCharacters()).Message);
        Assert.Equal(first.Message, Assert.Throws<InvalidDataException>(() =>
            index.FindDonor(AseParser.ParseFile(upper), upper)).Message);
        Assert.Equal(1, AseCommand.ListGroups(_directory));
        var output = Path.Combine(_directory, "output");
        Assert.Equal(1, AseCommand.Execute(_directory, output, false, false, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Recursive exports borrow each animation's local surface and retain its exact URI in the output.</summary>
    [Fact]
    public void RecursiveCliExportResolvesCompanionsPerSourceDirectory()
    {
        Write(Path.Combine("first", "alphastop.ASE"), true);
        Write(Path.Combine("first", "alphawalk.ase"), false);
        Write(Path.Combine("second", "betastop.aSe"), true, "0.25");
        var animation = Write(Path.Combine("second", "betawalk.ASE"), false);
        var output = Path.Combine(_directory, "output");

        Assert.Equal(0, AseCommand.Execute(_directory, output, false, false, TestContext.Current.CancellationToken));
        Assert.Equal(4, Directory.GetFiles(output, "*.glb").Length);
        var model = ModelRoot.Load(Path.Combine(output, "betawalk.glb"));
        var primitive = Assert.Single(Assert.Single(model.LogicalMeshes).Primitives);
        var coordinates = primitive.GetVertexAccessor("TEXCOORD_0").AsVector2Array();
        Assert.Equal(0.25f, coordinates.Max(static point => point.X));
        Assert.Equal(new Uri(animation).AbsoluteUri,
            model.Extras!["multitoolSceneSource"]!["identity"]!.GetValue<string>());
    }

    /// <summary>Writes one independent triangle fixture with optional UVs beneath the owned temporary directory.</summary>
    /// <param name="relativePath">The desired exact relative filename and optional subdirectory.</param>
    /// <param name="surface">Whether the mesh supplies its own texture coordinates.</param>
    /// <param name="maximumU">An invariant ASE scalar distinguishing the surface from other donors.</param>
    /// <returns>The exact absolute path written.</returns>
    private string Write(string relativePath, bool surface, string maximumU = "1")
    {
        var path = Path.Combine(_directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var mapping = surface ? $$"""
            *MESH_NUMTVERTEX 3
            *MESH_TVERTLIST {
                *MESH_TVERT 0 0 0 0
                *MESH_TVERT 1 {{maximumU}} 0 0
                *MESH_TVERT 2 0 1 0
            }
            *MESH_NUMTVFACES 1
            *MESH_TFACELIST {
                *MESH_TFACE 0 0 1 2
            }
            """ : "";
        File.WriteAllText(path, $$"""
            *3DSMAX_ASCIIEXPORT 200
            *GEOMOBJECT {
                *NODE_NAME "triangle"
                *MESH {
                    *TIMEVALUE 0
                    *MESH_NUMVERTEX 3
                    *MESH_NUMFACES 1
                    *MESH_VERTEX_LIST {
                        *MESH_VERTEX 0 0 0 0
                        *MESH_VERTEX 1 1 0 0
                        *MESH_VERTEX 2 0 1 0
                    }
                    *MESH_FACE_LIST {
                        *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1
                    }
                    {{mapping}}
                }
            }
            """);
        return path;
    }
}
