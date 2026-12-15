using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class MatchPoolTests
{
    private const string Model = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public interface IItemModel { int Id { get; } }

public sealed class NoteModel : IItemModel { public int Id { get; set; } public string Text { get; set; } = """"; }
public sealed class LinkModel : IItemModel { public int Id { get; set; } public string Url { get; set; } = """"; }
public sealed class FolderModel : IItemModel { public int Id { get; set; } public ContainerModel Content { get; set; } = new(); }

public sealed class ContainerModel
{
    public int Id { get; set; }
    public List<IItemModel> Items { get; set; } = new();
}

public abstract class Item
{
    public int Id { get; set; }
    public int Position { get; set; } = -1;
    public Container? Parent { get; set; }
}

public sealed class Note : Item { public string Text { get; set; } = """"; }
public sealed class Link : Item { public string Url { get; set; } = """"; }
public sealed class Folder : Item { public Container Content { get; set; } = new(); }

public sealed class Container
{
    public int Id { get; set; }
    public List<Item> Items { get; set; } = new();
}

public sealed class TreeContext
{
    public MatchPool<int, Item> Items { get; } = new();

    public static TreeContext For(Container root)
    {
        var context = new TreeContext();
        Fill(root, context.Items);
        return context;
    }

    private static void Fill(Container container, MatchPool<int, Item> pool)
    {
        foreach (var item in container.Items)
        {
            pool.Add(item.Id, item);
            if (item is Folder folder)
            {
                Fill(folder.Content, pool);
            }
        }
    }
}

[MapBetween(typeof(NoteModel), typeof(Note), Context = typeof(TreeContext))]
[MapIgnoreProperty(typeof(Note), nameof(Note.Position))]
[MapIgnoreProperty(typeof(Note), nameof(Note.Parent))]
public static class NoteMap { }

[MapBetween(typeof(LinkModel), typeof(Link), Context = typeof(TreeContext))]
[MapIgnoreProperty(typeof(Link), nameof(Link.Position))]
[MapIgnoreProperty(typeof(Link), nameof(Link.Parent))]
public static class LinkMap { }

[MapBetween(typeof(FolderModel), typeof(Folder), Context = typeof(TreeContext), UpdateNestedInPlace = true)]
[MapIgnoreProperty(typeof(Folder), nameof(Folder.Position))]
[MapIgnoreProperty(typeof(Folder), nameof(Folder.Parent))]
public static class FolderMap { }

[MapBetween(typeof(IItemModel), typeof(Item), Context = typeof(TreeContext))]
[MapInclude(typeof(Item), typeof(NoteModel), typeof(Note))]
[MapInclude(typeof(Item), typeof(LinkModel), typeof(Link))]
[MapInclude(typeof(Item), typeof(FolderModel), typeof(Folder))]
[MapIgnoreProperty(typeof(Item), nameof(Item.Position))]
[MapIgnoreProperty(typeof(Item), nameof(Item.Parent))]
public static class ItemMap { }

[MapBetween(typeof(ContainerModel), typeof(Container), Context = typeof(TreeContext))]
[MapCollectionKey(typeof(Container), nameof(Container.Items), nameof(IItemModel.Id), nameof(Item.Id),
    Pool = nameof(TreeContext.Items), ParentProperty = nameof(Item.Parent), OrderProperty = nameof(Item.Position)/*EXTRA*/)]
public static class ContainerMap { }

public static class Show
{
    public static string Items(IEnumerable<Item> items)
        => string.Join("","", items.Select(i => i switch
        {
            Note n => $""Note{n.Id}:{n.Text}"",
            Link l => $""Link{l.Id}:{l.Url}"",
            Folder f => $""Folder{f.Id}"",
            _ => ""?""
        }));
}

public static class Scenario
{
    public static string MoveAddRemoveAndKeepInstances()
    {
        var note10 = new Note { Id = 10, Text = ""a"" };
        var link20 = new Link { Id = 20, Url = ""old"" };
        var note21 = new Note { Id = 21, Text = ""removed"" };
        var inner = new Container { Id = 2, Items = { link20, note21 } };
        var folder11 = new Folder { Id = 11, Content = inner };
        var link12 = new Link { Id = 12, Url = ""removed"" };
        var root = new Container { Id = 1, Items = { note10, folder11, link12 } };

        var source = new ContainerModel
        {
            Id = 1,
            Items =
            {
                new FolderModel
                {
                    Id = 11,
                    Content = new ContainerModel
                    {
                        Id = 2,
                        Items = { new NoteModel { Id = 10, Text = ""moved"" }, new LinkModel { Id = 20, Url = ""new"" } }
                    }
                },
                new NoteModel { Id = 0, Text = ""added"" },
            }
        };

        var context = TreeContext.For(root);
        var result = source.ToContainer(root, context);
        var folder = (Folder)result.Items[0];

        return string.Join(""|"", new[]
        {
            ReferenceEquals(result, root).ToString(),
            ReferenceEquals(folder, folder11).ToString(),
            ReferenceEquals(folder.Content, inner).ToString(),
            ReferenceEquals(folder.Content.Items[0], note10).ToString(),
            ReferenceEquals(folder.Content.Items[1], link20).ToString(),
            Show.Items(result.Items),
            Show.Items(folder.Content.Items),
            string.Join("","", result.Items.Concat(folder.Content.Items).Select(i => i.Position)),
            string.Join("","", result.Items.Concat(folder.Content.Items).Select(i => i.Parent?.Id)),
            string.Join("","", context.Items.Remaining.Select(i => i.Id)),
        });
    }

    public static string Run(ContainerModel source, Container root)
    {
        try
        {
            source.ToContainer(root, TreeContext.For(root));
            return Show.Items(root.Items);
        }
        catch (InvalidOperationException ex)
        {
            return ""threw: "" + ex.Message;
        }
    }

    public static string UnknownKeyThrows()
        => Run(new ContainerModel { Id = 1, Items = { new NoteModel { Id = 99 } } }, new Container { Id = 1 });

    public static string TypeChangeUnderTheSameIdThrows()
        => Run(new ContainerModel { Id = 1, Items = { new LinkModel { Id = 10, Url = ""u"" } } }, new Container { Id = 1, Items = { new Note { Id = 10 } } });

    public static string SameKeyTwiceTakesItOnce()
        => Run(new ContainerModel { Id = 1, Items = { new NoteModel { Id = 10, Text = ""x"" }, new NoteModel { Id = 10, Text = ""y"" } } }, new Container { Id = 1, Items = { new Note { Id = 10 } } });
}
";

    private static GeneratorTestResult RunClean(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM031");
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void ItemsMoveBetweenContainers_KeepingEveryTrackedInstance_WithParentAndOrderSet()
    {
        var result = RunClean(Model);

        Assert.Equal(
            "True|True|True|True|True|Folder11,Note0:added|Note10:moved,Link20:new|0,1,0,1|1,1,2,2|21,12",
            Invoke(result, "MoveAddRemoveAndKeepInstances"));
    }

    [Fact]
    public void UnknownKey_TypeChange_AndASecondTake_Throw()
    {
        var result = RunClean(Model);

        Assert.Equal("threw: No existing 'Sample.Item' with key '99' is left in the pool for 'Items'.", Invoke(result, "UnknownKeyThrows"));
        Assert.StartsWith("threw: Can't update a 'Sample.Note' from a 'Sample.LinkModel'", Invoke(result, "TypeChangeUnderTheSameIdThrows"));
        Assert.Equal("threw: No existing 'Sample.Item' with key '10' is left in the pool for 'Items'.", Invoke(result, "SameKeyTwiceTakesItOnce"));
    }

    [Fact]
    public void IsNew_DecidesWhichItemsAreCreated()
    {
        var result = RunClean(Model
            .Replace("/*EXTRA*/", ", IsNew = nameof(IsNewItem)")
            .Replace("public static class ContainerMap { }", "public static class ContainerMap { public static bool IsNewItem(IItemModel item) => item.Id < 0; }") + @"
public static class IsNewScenario
{
    public static string Run()
        => Scenario.Run(new ContainerModel { Id = 1, Items = { new NoteModel { Id = -1, Text = ""new"" }, new NoteModel { Id = 0, Text = ""zero"" } } }, new Container { Id = 1, Items = { new Note { Id = 0 } } });
}
");

        Assert.Equal("Note-1:new,Note0:zero", (string)result.Assembly!.GetType("Sample.IsNewScenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void RebuildWithoutAPool_FollowsSourceOrder_AndKeepsUnmatchedItemsAfterwardsWhenAsked()
    {
        var result = RunClean(@"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Rule))]
public sealed class RuleDto { public int Id { get; set; } public string Name { get; set; } = """"; }
public sealed class Rule { public int Id { get; set; } public string Name { get; set; } = """"; public int Order { get; set; } }

[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id), Rebuild = true)]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

[MapTo(typeof(KeptBoard))]
[MapCollectionKey(typeof(KeptBoard), nameof(KeptBoard.Rules), nameof(RuleDto.Id), nameof(Rule.Id), OrderProperty = nameof(Rule.Order), OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class KeptBoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class KeptBoard { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var one = new Rule { Id = 1 };
        var two = new Rule { Id = 2 };
        var board = new Board { Rules = { one, two } };
        new BoardDto { Rules = { new RuleDto { Id = 3, Name = ""c"" }, new RuleDto { Id = 2, Name = ""b"" }, new RuleDto { Id = 1, Name = ""a"" } } }.ToBoard(board);

        var kept = new KeptBoard { Rules = { new Rule { Id = 7, Name = ""kept"" }, new Rule { Id = 1 } } };
        new KeptBoardDto { Rules = { new RuleDto { Id = 1, Name = ""a"" } } }.ToKeptBoard(kept);

        return string.Join("","", board.Rules.Select(r => r.Id + r.Name)) + ""|"" + ReferenceEquals(board.Rules[2], one)
            + ""|"" + string.Join("","", kept.Rules.Select(r => $""{r.Id}{r.Name}@{r.Order}""));
    }
}
");

        Assert.Equal("3c,2b,1a|True|1a@0,7kept@1", Invoke(result, "Run"));
    }

    [Theory]
    [InlineData("/*EXTRA*/", ", IsNew = \"Missing\"", "has no static bool method 'Missing(Sample.IItemModel)'")]
    [InlineData("Pool = nameof(TreeContext.Items)", "Pool = nameof(TreeContext.Wrong)", "'Sample.TreeContext.Wrong' must be a MatchPool<int, Sample.Item>")]
    [InlineData("Pool = nameof(TreeContext.Items)", "Pool = \"Nope\"", "'Sample.TreeContext' has no accessible property or field 'Nope'")]
    [InlineData("ParentProperty = nameof(Item.Parent)", "ParentProperty = nameof(Item.Id)", "'Sample.Item.Id' is 'int', which a 'Sample.Container' can't be assigned to")]
    [InlineData("OrderProperty = nameof(Item.Position)", "OrderProperty = nameof(Item.Parent)", "has no settable int property 'Parent'")]
    public void InvalidOptions_AreReportedAsAM031(string find, string replace, string reason)
    {
        var result = GeneratorTestHelper.Run(Model
            .Replace("public MatchPool<int, Item> Items { get; } = new();", "public MatchPool<int, Item> Items { get; } = new();\n    public MatchPool<string, Item> Wrong { get; } = new();")
            .Replace(find, replace));

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(reason));
    }

    [Fact]
    public void PoolWithoutAContext_IsReportedAsAM031()
    {
        var result = GeneratorTestHelper.Run(@"
using System.Collections.Generic;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Rule))]
public sealed class RuleDto { public int Id { get; set; } }
public sealed class Rule { public int Id { get; set; } }

[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id), Pool = ""Rules"")]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("the mapping has no Context"));
    }
}
