using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class ConstructorMatchingTests
{
    private static GeneratorTestResult RunClean(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id is "AM006" or "AM001");
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void ClassWithCamelCaseParametersAndGetOnlyProperties_IsBuiltThroughItsConstructor()
    {
        var result = RunClean(@"
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(ExternalItem))]
public sealed class Item
{
    public string Name { get; set; } = """";
    public int Count { get; set; }
    public string Label { get; set; } = """";
}

public sealed class ExternalItem
{
    public ExternalItem(string name, int? count)
    {
        Name = name;
        Count = count;
    }

    public string Name { get; }
    public int? Count { get; }
    public string Label { get; set; } = """";
    public string Display => Name + Label;
}

public static class Scenario
{
    private static readonly Item[] Items = { new Item { Name = ""a"", Count = 2, Label = ""x"" } };

    private static string Describe(ExternalItem i) => $""{i.Name}/{i.Count}/{i.Label}"";

    public static string Mapped() => Describe(Items[0].ToExternalItem());

    public static string Projected() => Describe(Items.AsQueryable().ProjectToExternalItem().Single());
}
");

        Assert.Contains("new global::Sample.ExternalItem(source.Name, source.Count)", result.GeneratedSource);
        Assert.Equal("a/2/x", Invoke(result, "Mapped"));
        Assert.Equal("a/2/x", Invoke(result, "Projected"));
    }

    [Fact]
    public void MapUsingOnAGetOnlyProperty_ComputesTheConstructorArgument()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(ExternalItem))]
[MapUsing(typeof(ExternalItem), nameof(ExternalItem.Count), nameof(CountOrNull))]
public sealed class Item
{
    public string Name { get; set; } = """";
    public int Count { get; set; }

    public static int? CountOrNull(Item source) => source.Count == 0 ? null : source.Count;
}

public sealed class ExternalItem
{
    public ExternalItem(string name, int? count)
    {
        Name = name;
        Count = count;
    }

    public string Name { get; }
    public int? Count { get; }
}

public static class Scenario
{
    public static string Mapped()
        => $""{new Item { Name = ""a"", Count = 0 }.ToExternalItem().Count?.ToString() ?? ""null""},{new Item { Name = ""b"", Count = 3 }.ToExternalItem().Count}"";
}
");

        Assert.Equal("null,3", Invoke(result, "Mapped"));
    }

    [Fact]
    public void LargestMatchingConstructorWins_AndGetOnlyPropertiesOfOtherConstructorsAreLeftOut()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(ExternalItem))]
public sealed class Item
{
    public string Name { get; set; } = """";
}

public sealed class ExternalItem
{
    public ExternalItem(string name) : this(name, ""none"") { }

    public ExternalItem(string name, string code)
    {
        Name = name;
        Code = code;
    }

    public string Name { get; }
    public string Code { get; }
}

public static class Scenario
{
    public static string Mapped()
    {
        var item = new Item { Name = ""a"" }.ToExternalItem();
        return item.Name + ""/"" + item.Code;
    }
}
");

        Assert.Equal("a/none", Invoke(result, "Mapped"));
    }

    [Fact]
    public void UnmatchedParameter_IsNamedInAM006()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(ExternalItem))]
public sealed class Item
{
    public string Name { get; set; } = """";
}

public sealed class ExternalItem
{
    public ExternalItem(string name, int size)
    {
        Name = name;
        Size = size;
    }

    public string Name { get; }
    public int Size { get; }
}
");

        var diagnostic = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM006");
        Assert.Contains("parameter 'size'", diagnostic.GetMessage());
        Assert.Contains("'Size', which isn't mapped from the source", diagnostic.GetMessage());
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM001");
    }

    [Fact]
    public void ParameterTypeThatCannotBeConvertedTo_IsNamedInAM006()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(ExternalItem))]
public sealed class Item
{
    public long Size { get; set; }
}

public sealed class ExternalItem
{
    public ExternalItem(int size) { Size = size; }

    public long Size { get; }
}
");

        var diagnostic = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM006");
        Assert.Contains("is 'int', and property 'Size' is 'long'", diagnostic.GetMessage());
    }

    [Fact]
    public void GetOnlyPropertyOnTypeWithParameterlessConstructor_IsStillIgnored()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Dto))]
public sealed class Item
{
    public string Name { get; set; } = """";
}

public sealed class Dto
{
    public Dto() { }
    public Dto(string name) { Name = name; }

    public string Name { get; set; } = """";
    public string Upper => Name.ToUpperInvariant();
}

public static class Scenario
{
    public static string Mapped() => new Item { Name = ""a"" }.ToDto().Upper;
}
");

        Assert.Contains("new global::Sample.Dto()", result.GeneratedSource);
        Assert.Equal("A", Invoke(result, "Mapped"));
    }
}
