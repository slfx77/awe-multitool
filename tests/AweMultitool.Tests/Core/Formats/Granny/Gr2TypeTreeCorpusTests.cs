using AweMultitool.Core.Formats.Granny;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Acceptance gate for managed expansion and self-describing type layouts together.</summary>
public sealed class Gr2TypeTreeCorpusTests(TestPaths paths)
{
    [CorpusFact]
    public void EveryRootTypeAndObjectInTheFiveGameCorpusWalksWithinExpandedSections()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var files = 0;
        var schemas = 0;
        var members = 0;
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                var container = Gr2Container.Parse(File.ReadAllBytes(path), Path.GetFileName(path));
                var tree = Gr2TypeTree.Parse(container);
                files++;

                Assert.NotEmpty(tree.RootType.Members);
                Assert.Equal(container.RootObject, tree.RootObject.Address);
                foreach (var member in tree.RootObject.Members)
                {
                    Assert.Equal(member.Definition.Size, member.ReadRaw().Length);
                }

                var pending = new Stack<Gr2Address>();
                var visited = new HashSet<Gr2Address>();
                pending.Push(container.RootTypeDefinition);
                while (pending.TryPop(out var address))
                {
                    if (!visited.Add(address))
                    {
                        continue;
                    }

                    Gr2TypeDefinition type;
                    try
                    {
                        type = tree.GetTypeDefinition(address);
                    }
                    catch (Exception error)
                    {
                        throw new InvalidDataException(
                            $"{Path.GetFileName(path)} failed schema walk at {address}", error);
                    }
                    schemas++;
                    members += type.Members.Count;
                    foreach (var reference in type.Members.Select(member => member.ReferenceType))
                    {
                        if (reference is { } target)
                        {
                            pending.Push(target);
                        }
                    }
                }
            }
        }

        Assert.Equal(3_143, files);
        Assert.Equal(112_390, schemas);
        Assert.Equal(412_204, members);
    }
}
