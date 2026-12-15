using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class MapIncludeWhenTests
{
    private const string Model = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public enum ItemKind { Plain, Note, Link }

[MapTo(typeof(Item)/*MISMATCH*/)]
[MapIncludeWhen(typeof(Item), typeof(NoteItem), nameof(IsNote)/*NOTE*/)]
[MapIncludeWhen(typeof(Item), typeof(LinkItem), nameof(IsLink)/*LINK*/)]
[MapTo(typeof(NoteItem))]
[MapTo(typeof(LinkItem))]
public sealed class ItemModel
{
    public int Id { get; set; }
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = """";
    public string Text { get; set; } = """";
    public string Url { get; set; } = """";

    public static bool IsNote(ItemModel model) => model.Kind == ItemKind.Note;
    public static bool IsLink(ItemModel model) => model.Kind == ItemKind.Link;
}

public class Item
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
}

public sealed class NoteItem : Item { public string Text { get; set; } = """"; }
public sealed class LinkItem : Item { public string Url { get; set; } = """"; }

public static class Show
{
    public static string Item(Item item) => item switch
    {
        NoteItem m => $""Note{m.Id}:{m.Name}:{m.Text}"",
        LinkItem t => $""Link{t.Id}:{t.Name}:{t.Url}"",
        _ => $""Item{item.Id}:{item.Name}"",
    };
}

public static class Scenario
{
    private static readonly ItemModel[] Models =
    {
        new() { Id = 1, Kind = ItemKind.Note, Name = ""m"", Text = ""p"" },
        new() { Id = 2, Kind = ItemKind.Link, Name = ""t"", Url = ""x"" },
        new() { Id = 3, Kind = ItemKind.Plain, Name = ""n"" },
    };

    public static string MapNew()
        => string.Join("","", Models.Select(m => Show.Item(m.ToItem())));

    public static string MapThroughIMapper()
        => string.Join("","", Models.Select(m => Show.Item(new AnvilMap.AnvilMapService().Map<Item>((object)m))));

    public static string UpdateMatching()
    {
        var note = new NoteItem { Id = 1, Text = ""old"" };
        var updated = Models[0].ToItem(note);
        return ReferenceEquals(note, updated) + "":"" + Show.Item(updated);
    }

    public static string UpdateMismatch()
    {
        try
        {
            return Show.Item(Models[1].ToItem(new NoteItem { Id = 2 }));
        }
        catch (InvalidOperationException)
        {
            return ""threw"";
        }
    }
}
";

    private static GeneratorTestResult RunClean(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM051");
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method, string type = "Sample.Scenario")
        => (string)result.Assembly!.GetType(type)!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void PredicatesPickTheDerivedDestination_AndTheBaseMappingIsTheFallback()
    {
        var result = RunClean(Model);

        Assert.Equal("Note1:m:p,Link2:t:x,Item3:n", Invoke(result, "MapNew"));
        Assert.Equal("Note1:m:p,Link2:t:x,Item3:n", Invoke(result, "MapThroughIMapper"));
    }

    [Fact]
    public void Update_UsesTheMatchingDerivedMapping_AndFollowsOnTypeMismatch()
    {
        var result = RunClean(Model);

        Assert.Equal("True:Note1:m:p", Invoke(result, "UpdateMatching"));
        Assert.Equal("threw", Invoke(result, "UpdateMismatch"));

        var replacing = RunClean(Model.Replace("/*MISMATCH*/", ", OnTypeMismatch = TypeMismatchBehavior.Replace"));
        Assert.Equal("Link2:t:x", Invoke(replacing, "UpdateMismatch"));
    }

    [Fact]
    public void PredicatesComeBeforeTypeTests_InDeclarationOrder()
    {
        var result = RunClean(Model
            .Replace("public static bool IsLink(ItemModel model) => model.Kind == ItemKind.Link;", "public static bool IsLink(ItemModel model) => model.Kind != ItemKind.Plain;") + @"
public static class OrderScenario
{
    public static string Run() => Show.Item(new ItemModel { Id = 1, Kind = ItemKind.Note }.ToItem());
}
");

        Assert.Equal("Note1::", Invoke(result, "Run", "Sample.OrderScenario"));
    }

    [Fact]
    public void AbstractDestination_WithNoMatchingPredicate_Throws()
    {
        var result = RunClean(Model.Replace("public class Item", "public abstract class Item") + @"
public static class AbstractScenario
{
    public static string Run()
    {
        try
        {
            return Show.Item(new ItemModel { Kind = ItemKind.Plain }.ToItem());
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains(""[MapIncludeWhen]"") ? ""threw"" : ex.Message;
        }
    }
}
");

        Assert.Equal("threw", Invoke(result, "Run", "Sample.AbstractScenario"));
    }

    [Fact]
    public void PredicateTakingTheContext_ReceivesIt()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

public sealed class Options { public bool Detailed { get; set; } }

[MapTo(typeof(Shape), Context = typeof(Options))]
[MapIncludeWhen(typeof(Shape), typeof(DetailedShape), nameof(WantsDetail))]
[MapTo(typeof(DetailedShape), Context = typeof(Options))]
public sealed class ShapeModel
{
    public string Name { get; set; } = """";
    public static bool WantsDetail(ShapeModel model, Options options) => options.Detailed;
}

public class Shape { public string Name { get; set; } = """"; }
public sealed class DetailedShape : Shape { }

public static class Scenario
{
    public static string Run()
        => new ShapeModel().ToShape(new Options { Detailed = true }).GetType().Name + "","" + new ShapeModel().ToShape(new Options()).GetType().Name;
}
");

        Assert.Equal("DetailedShape,Shape", Invoke(result, "Run"));
    }

    [Fact]
    public void Projection_InlinesThePredicates_WhenAsked()
    {
        var result = RunClean(Model
            .Replace("/*NOTE*/", ", InlineInProjection = true")
            .Replace("/*LINK*/", ", InlineInProjection = true") + @"
public static class ProjectionScenario
{
    public static string Run()
        => string.Join("","", new[]
        {
            new ItemModel { Id = 1, Kind = ItemKind.Note, Name = ""m"", Text = ""p"" },
            new ItemModel { Id = 2, Kind = ItemKind.Link, Name = ""t"", Url = ""x"" },
            new ItemModel { Id = 3, Name = ""n"" },
        }.AsQueryable().ProjectToItem().ToList().Select(Show.Item));
}
");

        Assert.Equal("Note1:m:p,Link2:t:x,Item3:n", Invoke(result, "Run", "Sample.ProjectionScenario"));
        Assert.Contains("(source).Kind == global::Sample.ItemKind.Note", result.GeneratedSource!);
    }

    [Fact]
    public void Projection_IsSkippedWithAM050_WhenAPredicateIsntInlined()
    {
        var result = RunClean(Model.Replace("/*NOTE*/", ", InlineInProjection = true"));

        var skipped = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM050");
        Assert.Contains("its [MapIncludeWhen] predicate 'IsLink' isn't inlined", skipped.GetMessage());
        Assert.DoesNotContain("ProjectToItem(", result.GeneratedSource);
    }

    [Theory]
    [InlineData("nameof(IsNote)/*NOTE*/", "\"Missing\"", "has no static bool method 'Missing(Sample.ItemModel)'")]
    [InlineData("[MapTo(typeof(NoteItem))]", "", "there's no mapping from 'Sample.ItemModel' to 'Sample.NoteItem'")]
    [InlineData("public sealed class NoteItem : Item", "public sealed class NoteItem", "'Sample.NoteItem' doesn't derive from 'Sample.Item'")]
    [InlineData("public static bool IsNote(", "private static bool IsNote(", "its predicate 'IsNote' is private or protected")]
    public void InvalidDeclarations_AreReportedAsAM051(string find, string replace, string reason)
    {
        var result = GeneratorTestHelper.Run(Model.Replace(find, replace));

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM051" && d.GetMessage().Contains(reason));
    }

    [Fact]
    public void InheritConfiguration_AppliesTheBaseMappingsPropertyConfiguration()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Shape))]
[MapProperty(typeof(Shape), nameof(Title), nameof(Shape.Name))]
[MapIncludeWhen(typeof(Shape), typeof(Circle), nameof(IsCircle), InheritConfiguration = true)]
[MapTo(typeof(Circle))]
public sealed class ShapeModel
{
    public string Title { get; set; } = """";
    public bool Round { get; set; }
    public static bool IsCircle(ShapeModel model) => model.Round;
}

public class Shape { public string Name { get; set; } = """"; }
public sealed class Circle : Shape { }

public static class Scenario
{
    public static string Run()
    {
        var shape = new ShapeModel { Title = ""c"", Round = true }.ToShape();
        return shape.GetType().Name + "":"" + shape.Name;
    }
}
");

        Assert.Equal("Circle:c", Invoke(result, "Run"));
    }
}
