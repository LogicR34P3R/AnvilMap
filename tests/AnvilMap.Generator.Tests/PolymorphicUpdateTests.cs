namespace AnvilMap.Generator.Tests;

public class PolymorphicUpdateTests
{
    private const string Model = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public interface IItemModel
{
    int Id { get; }
    string Name { get; }
}

public sealed class NoteModel : IItemModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public string Text { get; set; } = """";
}

public sealed class LinkModel : IItemModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public string Url { get; set; } = """";
}

public sealed class FolderModel : IItemModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public ContainerModel Content { get; set; } = new();
}

public sealed class ContainerModel
{
    public int Id { get; set; }
    public List<IItemModel> Items { get; set; } = new();
}

public abstract class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
    public int Position { get; set; }
}

public sealed class Note : Item { public string Text { get; set; } = """"; }
public sealed class Link : Item { public string Url { get; set; } = """"; }
public sealed class Folder : Item { public Container Content { get; set; } = new(); }

public sealed class Container
{
    public int Id { get; set; }
    public List<Item> Items { get; set; } = new();
}

public static class Maps
{
    [MapBetween(typeof(IItemModel), typeof(Item)/*MISMATCH*/)]
    [MapInclude(typeof(Item), typeof(NoteModel), typeof(Note))]
    [MapInclude(typeof(Item), typeof(LinkModel), typeof(Link))]
    [MapInclude(typeof(Item), typeof(FolderModel), typeof(Folder))]
    public static class ItemMap { }

    [MapBetween(typeof(NoteModel), typeof(Note))]
    public static class NoteMap { }

    [MapBetween(typeof(LinkModel), typeof(Link))]
    public static class LinkMap { }

    [MapBetween(typeof(FolderModel), typeof(Folder))]
    [MapIgnoreProperty(typeof(Folder), nameof(Folder.Content))]
    public static class FolderMap { }

    [MapBetween(typeof(ContainerModel), typeof(Container))]
    [MapCollectionKey(typeof(Container), nameof(Container.Items), nameof(IItemModel.Id), nameof(Item.Id))]
    public static class ContainerMap { }
}

public static class Describe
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
";

    private const string Scenarios = @"
public static class Scenario
{
    public static string CreatesTheDerivedType()
    {
        IItemModel note = new NoteModel { Id = 1, Text = ""a"" };
        IItemModel link = new LinkModel { Id = 2, Url = ""u"" };
        return Describe.Items(new[] { note.ToItem(), link.ToItem() });
    }

    public static string UnknownImplementationThrows()
    {
        try
        {
            new Unknown().ToItem();
            return ""mapped"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    public static string UpdatesTheSameInstance()
    {
        Item existing = new Note { Id = 1, Text = ""old"", Position = 7 };
        IItemModel source = new NoteModel { Id = 1, Text = ""new"" };
        var returned = source.ToItem(existing);
        return $""{ReferenceEquals(returned, existing)}|{((Note)existing).Text}|{existing.Position}"";
    }

    public static string TypeMismatch()
    {
        Item existing = new Note { Id = 1, Text = ""old"" };
        IItemModel source = new LinkModel { Id = 1, Url = ""u"" };
        try
        {
            var returned = source.ToItem(existing);
            return $""{ReferenceEquals(returned, existing)}|{Describe.Items(new[] { returned })}"";
        }
        catch (InvalidOperationException ex)
        {
            return ""threw: "" + ex.Message;
        }
    }

    public static string KeyedCollection()
    {
        var keep = new Note { Id = 1, Text = ""old"" };
        var changeType = new Note { Id = 2, Text = ""note"" };
        var remove = new Link { Id = 3, Url = ""gone"" };
        var container = new Container { Id = 9, Items = { keep, changeType, remove } };

        var source = new ContainerModel
        {
            Id = 9,
            Items =
            {
                new NoteModel { Id = 1, Text = ""kept"" },
                new LinkModel { Id = 2, Url = ""now a link"" },
                new LinkModel { Id = 4, Url = ""added"" },
            }
        };

        try
        {
            source.ToContainer(container);
        }
        catch (InvalidOperationException)
        {
            return ""threw|"" + Describe.Items(container.Items);
        }

        return $""{ReferenceEquals(container.Items.Single(i => i.Id == 1), keep)}|{Describe.Items(container.Items.OrderBy(i => i.Id))}"";
    }
}

public static class OrderScenario
{
    public static string ReplacedItemKeepsItsPosition()
    {
        var container = new Container { Id = 9, Items = { new Note { Id = 1 }, new Note { Id = 2 }, new Note { Id = 3 } } };
        new ContainerModel
        {
            Id = 9,
            Items = { new NoteModel { Id = 1 }, new LinkModel { Id = 2, Url = ""u"" }, new NoteModel { Id = 3 } }
        }.ToContainer(container);
        return Describe.Items(container.Items);
    }
}

public sealed class Unknown : IItemModel
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
}
";

    private static GeneratorTestResult RunScenario(bool replace = false)
    {
        var model = replace ? Model.Replace("/*MISMATCH*/", ", OnTypeMismatch = TypeMismatchBehavior.Replace") : Model;
        var result = GeneratorTestHelper.Run(model + Scenarios);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void InterfaceBaseSource_AndAbstractBaseDestination_AreAccepted()
    {
        var result = RunScenario();

        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id is "AM025" or "AM006" or "AM027");
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Warning).Select(d => d.ToString()));
        Assert.Equal("Note1:a,Link2:u", Invoke(result, "CreatesTheDerivedType"));
    }

    [Fact]
    public void AbstractDestination_UnknownImplementation_Throws()
    {
        var result = RunScenario();

        Assert.Equal("No [MapInclude] on the mapping from 'Sample.IItemModel' to 'Sample.Item' covers 'Sample.Unknown'.", Invoke(result, "UnknownImplementationThrows"));
        Assert.DoesNotContain("ToItemBase", result.GeneratedSource);
    }

    [Fact]
    public void TwoArgOverload_UpdatesTheExistingDerivedInstance()
    {
        var result = RunScenario();

        Assert.Contains("public static global::Sample.Item ToItem(this global::Sample.IItemModel source, global::Sample.Item destination)", result.GeneratedSource);
        Assert.Equal("True|new|7", Invoke(result, "UpdatesTheSameInstance"));
    }

    [Fact]
    public void TypeMismatch_ThrowsByDefault()
    {
        var result = RunScenario();

        Assert.Equal(
            "threw: Can't update a 'Sample.Note' from a 'Sample.LinkModel', which maps to 'Sample.Link'. Map to a new instance, or set OnTypeMismatch = TypeMismatchBehavior.Replace to have one returned.",
            Invoke(result, "TypeMismatch"));
    }

    [Fact]
    public void TypeMismatch_WithReplace_ReturnsANewInstance()
    {
        var result = RunScenario(replace: true);

        Assert.Equal("False|Link1:u", Invoke(result, "TypeMismatch"));
        Assert.Equal("True|new|7", Invoke(result, "UpdatesTheSameInstance"));
    }

    [Fact]
    public void KeyedCollection_TypeChangeThrowsByDefault()
    {
        var result = RunScenario();

        Assert.StartsWith("threw|", Invoke(result, "KeyedCollection"));
    }

    [Fact]
    public void KeyedCollection_WithReplace_SwapsTheItemAndKeepsTheRest()
    {
        var result = RunScenario(replace: true);

        Assert.Equal("True|Note1:kept,Link2:now a link,Link4:added", Invoke(result, "KeyedCollection"));
    }

    private const string TreeUpdater = @"
public static class ContainerUpdater
{
    public static Container Apply(ContainerModel source, Container destination)
    {
        var items = new Dictionary<int, Item>();
        var containers = new Dictionary<int, Container>();
        Index(destination, items, containers);
        return Update(source, destination, items, containers);
    }

    private static void Index(Container container, Dictionary<int, Item> items, Dictionary<int, Container> containers)
    {
        containers.Add(container.Id, container);
        foreach (var item in container.Items)
        {
            items.Add(item.Id, item);
            if (item is Folder folder)
            {
                Index(folder.Content, items, containers);
            }
        }
    }

    private static Container Update(ContainerModel source, Container destination, Dictionary<int, Item> items, Dictionary<int, Container> containers)
    {
        if (destination.Id != source.Id)
        {
            destination = source.Id == 0
                ? new Container()
                : containers.Remove(source.Id, out var found) ? found : throw new InvalidOperationException($""No container {source.Id}."");
        }

        destination.Items.Clear();

        for (var i = 0; i < source.Items.Count; i++)
        {
            var sourceItem = source.Items[i];
            var item = sourceItem.Id == 0
                ? sourceItem.ToItem()
                : items.Remove(sourceItem.Id, out var existing)
                    ? sourceItem.ToItem(existing)
                    : throw new InvalidOperationException($""No item {sourceItem.Id}."");

            item.Position = i;
            if (sourceItem is FolderModel folderModel && item is Folder folder)
            {
                folder.Content = Update(folderModel.Content, folder.Content, items, containers);
            }

            destination.Items.Add(item);
        }

        return destination;
    }
}

public static class TreeScenario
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

        var result = ContainerUpdater.Apply(source, root);
        var folder = (Folder)result.Items[0];

        return string.Join(""|"", new[]
        {
            ReferenceEquals(result, root).ToString(),
            ReferenceEquals(folder, folder11).ToString(),
            ReferenceEquals(folder.Content, inner).ToString(),
            ReferenceEquals(folder.Content.Items[0], note10).ToString(),
            ReferenceEquals(folder.Content.Items[1], link20).ToString(),
            Describe.Items(result.Items),
            Describe.Items(folder.Content.Items),
            string.Join("","", result.Items.Concat(folder.Content.Items).Select(i => i.Position)),
        });
    }

    public static string TypeChangeUnderTheSameIdThrows()
    {
        var root = new Container { Id = 1, Items = { new Note { Id = 10, Text = ""a"" } } };
        var source = new ContainerModel { Id = 1, Items = { new LinkModel { Id = 10, Url = ""u"" } } };

        try
        {
            ContainerUpdater.Apply(source, root);
            return ""updated"";
        }
        catch (InvalidOperationException)
        {
            return ""threw"";
        }
    }
}
";

    [Fact]
    public void HandWrittenTreeUpdater_MovesItemsBetweenContainers_AndKeepsEveryExistingInstance()
    {
        var result = GeneratorTestHelper.Run(Model + Scenarios + TreeUpdater);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);

        var scenario = result.Assembly!.GetType("Sample.TreeScenario")!;

        Assert.Equal(
            "True|True|True|True|True|Folder11,Note0:added|Note10:moved,Link20:new|0,1,0,1",
            (string)scenario.GetMethod("MoveAddRemoveAndKeepInstances")!.Invoke(null, null)!);
        Assert.Equal("threw", (string)scenario.GetMethod("TypeChangeUnderTheSameIdThrows")!.Invoke(null, null)!);
    }

    private const string ContextSource = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class ViewContext
{
    public Dictionary<int, int> Clicks { get; } = new() { [2] = 42 };
}

public abstract class Item { public int Id { get; set; } public string Name { get; set; } = """"; }
public sealed class Note : Item { public string Text { get; set; } = """"; }
public sealed class Link : Item { public string Url { get; set; } = """"; }

public interface IItemView { int Id { get; } }
public sealed class NoteView : IItemView { public int Id { get; set; } public string Text { get; set; } = """"; }
public sealed class LinkView : IItemView { public int Id { get; set; } public string Url { get; set; } = """"; public int Clicks { get; set; } }

public sealed class Plain { public int Id { get; set; } }
[MapTo(typeof(Plain))]
public sealed class PlainModel { public int Id { get; set; } }

public static class Views
{
    [MapBetween(typeof(Item), typeof(IItemView), Context = typeof(ViewContext))]
    [MapInclude(typeof(IItemView), typeof(Note), typeof(NoteView))]
    [MapInclude(typeof(IItemView), typeof(Link), typeof(LinkView))]
    public static class ItemView { }

    [MapBetween(typeof(Note), typeof(NoteView))]
    public static class NoteViewMap { }

    [MapBetween(typeof(Link), typeof(LinkView), Context = typeof(ViewContext))]
    [MapUsing(typeof(LinkView), nameof(LinkView.Clicks), nameof(ResolveClicks))]
    public static class LinkViewMap
    {
        public static int ResolveClicks(Link source, ViewContext context) => context.Clicks[source.Id];
    }
}

public static class Scenario
{
    private static readonly IMapper Mapper = new AnvilMapService();

    private static string Describe(IItemView view) => view switch
    {
        NoteView n => $""NoteView{n.Id}:{n.Text}"",
        LinkView l => $""LinkView{l.Id}:{l.Url}:{l.Clicks}"",
        _ => ""?""
    };

    public static string ThroughIMapper()
    {
        var context = new ViewContext();
        Item[] items = { new Note { Id = 1, Text = ""t"" }, new Link { Id = 2, Url = ""u"" } };
        return string.Join("","", items.Select(i => Describe(Mapper.Map<IItemView>(i, context))));
    }

    public static string DerivedDirectly() => Describe(Mapper.Map<LinkView>(new Link { Id = 2, Url = ""u"" }, new ViewContext()));

    public static string MapInto()
    {
        var existing = new LinkView { Id = 2 };
        var returned = Mapper.Map<Link, LinkView>(new Link { Id = 2, Url = ""u"" }, existing, new ViewContext());
        return $""{ReferenceEquals(existing, returned)}|{Describe(existing)}"";
    }

    public static string WrongContextType()
    {
        try
        {
            Mapper.Map<IItemView>(new Link { Id = 2 }, ""not a context"");
            return ""mapped"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    public static string WithoutContext()
    {
        try
        {
            Mapper.Map<IItemView>(new Link { Id = 2 });
            return ""mapped"";
        }
        catch (InvalidOperationException)
        {
            return ""threw"";
        }
    }

    public static string MappingWithoutContextIgnoresIt() => Mapper.Map<Plain>(new PlainModel { Id = 5 }, new ViewContext()).Id.ToString();
}
";

    private static string InvokeContext(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void IMapper_PassesTheContextThroughAPolymorphicMappingToTheDerivedMapping()
    {
        var result = GeneratorTestHelper.Run(ContextSource);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Warning).Select(d => d.ToString()));

        Assert.Equal("NoteView1:t,LinkView2:u:42", InvokeContext(result, "ThroughIMapper"));
        Assert.Equal("LinkView2:u:42", InvokeContext(result, "DerivedDirectly"));
        Assert.Equal("True|LinkView2:u:42", InvokeContext(result, "MapInto"));
    }

    [Fact]
    public void IMapper_ContextOfTheWrongType_Throws()
    {
        var result = GeneratorTestHelper.Run(ContextSource);

        Assert.Equal(
            "The mapping from 'Sample.Item' to 'Sample.IItemView' needs a context of type 'Sample.ViewContext', but was given a 'System.String'.",
            InvokeContext(result, "WrongContextType"));
    }

    [Fact]
    public void IMapper_ContextMappingWithoutAContext_Throws_AndAPlainMappingIgnoresOne()
    {
        var result = GeneratorTestHelper.Run(ContextSource);

        Assert.Equal("threw", InvokeContext(result, "WithoutContext"));
        Assert.Equal("5", InvokeContext(result, "MappingWithoutContextIgnoresIt"));
    }

    [Fact]
    public void AbstractDestination_ProjectionFallsBackToNull()
    {
        var result = GeneratorTestHelper.Run(@"
using System.Linq;
using AnvilMap;

namespace Sample;

public abstract class Shape { public int Id { get; set; } }
public sealed class Circle : Shape { public double Radius { get; set; } }
public sealed class Square : Shape { public double Side { get; set; } }

public abstract class ShapeDto { public int Id { get; set; } }
public sealed class CircleDto : ShapeDto { public double Radius { get; set; } }

public static class Maps
{
    [MapBetween(typeof(Shape), typeof(ShapeDto))]
    [MapInclude(typeof(ShapeDto), typeof(Circle), typeof(CircleDto))]
    public static class ShapeMap { }

    [MapBetween(typeof(Circle), typeof(CircleDto))]
    public static class CircleMap { }
}

public static class Scenario
{
    public static string Run()
    {
        var shapes = new Shape[] { new Circle { Id = 1, Radius = 2 }, new Square { Id = 2 } }.AsQueryable();
        return string.Join("","", shapes.ProjectToShapeDto().ToList().Select(s => s?.GetType().Name ?? ""null""));
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(": default(global::Sample.ShapeDto)!)", result.GeneratedSource);
        Assert.Equal("CircleDto,null", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void KeyedCollection_WithReplace_KeepsTheReplacedItemsPosition()
    {
        var result = RunScenario(replace: true);

        Assert.Equal("Note1:,Link2:u,Note3:", (string)result.Assembly!.GetType("Sample.OrderScenario")!.GetMethod("ReplacedItemKeepsItsPosition")!.Invoke(null, null)!);
    }
}
