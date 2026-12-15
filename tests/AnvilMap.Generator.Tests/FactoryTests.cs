using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class FactoryTests
{
    private const string ExternalTypes = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class ExternalItem
{
    public ExternalItem(string name, int? numberOfCharacters)
    {
        Name = name;
        Limit = numberOfCharacters;
    }

    public string Name { get; }
    public int? Limit { get; }
    public required string Code { get; init; }
    public string Label { get; set; } = """";
    public string Note { get; set; } = ""factory"";
}

public sealed class Ctx { public string Prefix { get; set; } = ""ctx-""; }
";

    private static GeneratorTestResult RunClean(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id is "AM006" or "AM013" or "AM049");
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    private const string Describe = @"
public static class Show
{
    public static string Item(ExternalItem i) => $""{i.Name}/{i.Limit?.ToString() ?? ""null""}/{i.Code}/{i.Label}/{i.Note}"";
}
";

    [Fact]
    public void FactoryBuildsTheInstance_AndSettablePropertiesAreMappedAfterIt()
    {
        var result = RunClean(ExternalTypes + Describe + @"
[MapTo(typeof(ExternalItem))]
[MapFactory(typeof(ExternalItem), nameof(Create))]
[MapIgnoreProperty(typeof(ExternalItem), nameof(ExternalItem.Note))]
public sealed class Item
{
    public string Name { get; set; } = """";
    public int Size { get; set; }
    public string Label { get; set; } = """";
    public string Note { get; set; } = ""source"";

    public static ExternalItem Create(Item source)
        => new ExternalItem(source.Name, source.Size == 0 ? null : source.Size) { Code = ""C"" + source.Size };
}

public static class Scenario
{
    public static string Mapped()
        => Show.Item(new Item { Name = ""a"", Size = 0, Label = ""l"" }.ToExternalItem()) + "","" + Show.Item(new Item { Name = ""b"", Size = 3 }.ToExternalItem());
}
");

        Assert.Contains("var destination = global::Sample.Item.Create(source);", result.GeneratedSource);
        Assert.Contains("destination.Label = source.Label;", result.GeneratedSource);
        Assert.DoesNotContain("ToExternalItem(this global::Sample.Item source, global::Sample.ExternalItem destination)", result.GeneratedSource);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM008");
        Assert.Equal("a/null/C0/l/factory,b/3/C3//factory", Invoke(result, "Mapped"));
    }

    [Fact]
    public void FactoryCanTakeTheContext_AndWorksForNestedAndCollectionProperties()
    {
        var result = RunClean(ExternalTypes + Describe + @"
[MapTo(typeof(ExternalItem), Context = typeof(Ctx))]
[MapFactory(typeof(ExternalItem), nameof(Create))]
public sealed class Item
{
    public string Name { get; set; } = """";

    public static ExternalItem Create(Item source, Ctx context) => new ExternalItem(context.Prefix + source.Name, null) { Code = ""x"" };
}

[MapTo(typeof(Holder), Context = typeof(Ctx))]
public sealed class HolderModel
{
    public Item Main { get; set; } = new();
    public List<Item> Items { get; set; } = new();
}

public sealed class Holder
{
    public ExternalItem? Main { get; set; }
    public List<ExternalItem> Items { get; set; } = new();
}

public static class Scenario
{
    public static string Mapped()
    {
        var holder = new HolderModel { Main = new Item { Name = ""m"" }, Items = { new Item { Name = ""i"" } } }.ToHolder(new Ctx());
        return holder.Main!.Name + "","" + holder.Items[0].Name;
    }
}
");

        Assert.Equal("ctx-m,ctx-i", Invoke(result, "Mapped"));
    }

    [Fact]
    public void WithoutInlining_TheMappingHasNoProjection_AndAParentLeavesThePropertyOut()
    {
        var result = GeneratorTestHelper.Run(ExternalTypes + @"
[MapTo(typeof(ExternalItem))]
[MapFactory(typeof(ExternalItem), nameof(Create))]
public sealed class Item
{
    public string Name { get; set; } = """";
    public static ExternalItem Create(Item source) => new ExternalItem(source.Name, null) { Code = ""x"" };
}

[MapTo(typeof(Holder))]
public sealed class HolderModel
{
    public string Title { get; set; } = """";
    public Item? Main { get; set; }
}

public sealed class Holder
{
    public string Title { get; set; } = """";
    public ExternalItem? Main { get; set; }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        var info = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM050");
        Assert.Equal(DiagnosticSeverity.Info, info.Severity);
        Assert.Contains("InlineInProjection = true or ProjectUsing", info.GetMessage());
        Assert.DoesNotContain("ProjectToExternalItem", result.GeneratedSource);
        Assert.Contains("ProjectToHolder", result.GeneratedSource);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM048" && d.GetMessage().Contains("'Main'"));
    }

    [Fact]
    public void InlineInProjection_SplicesTheFactoryAndMergesTheRemainingProperties()
    {
        var result = RunClean(ExternalTypes + Describe + @"
[MapTo(typeof(ExternalItem))]
[MapFactory(typeof(ExternalItem), nameof(Create), InlineInProjection = true)]
public sealed class Item
{
    public string Name { get; set; } = """";
    public int Size { get; set; }
    public string Label { get; set; } = """";
    public string Note { get; set; } = """";

    public static ExternalItem Create(Item source) => new ExternalItem(source.Name, source.Size == 0 ? null : source.Size) { Code = ""c"" };
}

public static class Scenario
{
    private static readonly Item[] Items = { new Item { Name = ""a"", Size = 2, Label = ""l"", Note = ""n"" } };

    public static string Mapped() => Show.Item(Items[0].ToExternalItem());

    public static string Projected() => Show.Item(Items.AsQueryable().ProjectToExternalItem().Single());
}
");

        Assert.Contains("ItemToExternalItemProjection = source => new ExternalItem((source).Name, (source).Size == 0 ? null : (source).Size) { Code = \"c\", Label = source.Label, Note = source.Note };", result.GeneratedSource!.Replace("global::Sample.", ""));
        Assert.Equal("a/2/c/l/n", Invoke(result, "Mapped"));
        Assert.Equal(Invoke(result, "Mapped"), Invoke(result, "Projected"));
    }

    [Fact]
    public void ProjectUsing_InlinesTheOtherFactory_EvenWhenTheFactoryTakesTheContext()
    {
        var result = RunClean(ExternalTypes + Describe + @"
[MapTo(typeof(ExternalItem), Context = typeof(Ctx))]
[MapFactory(typeof(ExternalItem), nameof(Create), ProjectUsing = nameof(CreateSql))]
public sealed class Item
{
    public string Name { get; set; } = """";

    public static ExternalItem Create(Item source, Ctx context) => new ExternalItem(context.Prefix + source.Name, null) { Code = ""mem"" };
    public static ExternalItem CreateSql(Item source) => new ExternalItem(source.Name, 1) { Code = ""sql"" };
}

public static class Scenario
{
    public static string Projected() => Show.Item(new[] { new Item { Name = ""a"" } }.AsQueryable().ProjectToExternalItem().Single());
}
");

        Assert.Equal("a/1/sql//factory", Invoke(result, "Projected"));
    }

    [Fact]
    public void InlineInProjection_WithABodyThatIsNotAnObjectCreation_ReportsAM050()
    {
        var result = GeneratorTestHelper.Run(ExternalTypes + @"
[MapTo(typeof(ExternalItem))]
[MapFactory(typeof(ExternalItem), nameof(Create), InlineInProjection = true)]
public sealed class Item
{
    public string Name { get; set; } = """";
    public static ExternalItem Create(Item source) => Build(source.Name);
    public static ExternalItem Build(string name) => new ExternalItem(name, null) { Code = ""x"" };
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        var info = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM050");
        Assert.Contains("isn't a single 'new ExternalItem(...)' expression", info.GetMessage());
    }

    [Theory]
    [InlineData("public static ExternalItem Make(Item source) => null!;", "has no static method 'Sample.ExternalItem Create(Sample.Item)'")]
    [InlineData("private static ExternalItem Create(Item source) => null!;", "is private or protected")]
    public void UnusableFactory_ReportsAM049_AndFallsBackToTheConstructor(string method, string reason)
    {
        var result = GeneratorTestHelper.Run(ExternalTypes + @"
[MapTo(typeof(ExternalItem))]
[MapFactory(typeof(ExternalItem), ""Create"")]
public sealed class Item
{
    public string Name { get; set; } = """";
    " + method + @"
}
");

        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM049");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(reason, error.GetMessage());
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM006");
    }
}
