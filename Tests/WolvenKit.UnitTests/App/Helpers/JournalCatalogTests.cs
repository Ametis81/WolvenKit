using System;
using System.IO;
using System.Linq;
using WolvenKit.App.Helpers;
using Xunit;

namespace WolvenKit.UnitTests.App.Helpers;

public class JournalCatalogTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    [Fact]
    public void LoadPreservesParentsAndUnsignedHashesAndSearchesOnlyOwnFields()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "quests.json"), """
            [{"id":"quests","className":"Root","hash":4294967295,"path":"ep1/quests","entries":[
              {"id":"q100","className":"Quest","path":"ep1/quests/q100","hash":42,
               "title":"Hello V","titleKey":"LocKey#123","journalPath":{"realPath":"codex/sample"}}]}]
            """);
        var catalog = JournalCatalog.Load(_directory.FullName);
        var root = Assert.Single(catalog.Roots);
        var child = Assert.Single(root.Children);
        Assert.Equal(uint.MaxValue, root.Hash);
        Assert.Same(root, child.Parent);
        Assert.Equal(2, catalog.Records.Count);
        foreach (var query in new[] { "hello", "lockey#123", "42", "codex/sample", "q100" })
        {
            Assert.True(child.Matches(query, "quests", "Quest", true));
        }
        Assert.False(root.Matches("Hello", null, null, null));
        Assert.False(child.Matches("", null, null, false));
        Assert.False(child.Matches("", "contacts", null, null));
    }

    [Fact]
    public void EmptyFolderAndInvalidHashAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => JournalCatalog.Load(_directory.FullName));
        File.WriteAllText(Path.Combine(_directory.FullName, "contacts.json"),
            """[{"id":"contacts","path":"contacts","className":"Root","hash":-1}]""");
        Assert.Throws<InvalidDataException>(() => JournalCatalog.Load(_directory.FullName));
    }

    public void Dispose() => _directory.Delete(true);
}
