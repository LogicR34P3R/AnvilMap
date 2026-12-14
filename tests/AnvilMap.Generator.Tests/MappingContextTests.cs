using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class MappingContextTests
{
    private const string Prelude = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public class MapContext
{
    public Dictionary<int, string> Owners { get; } = new() { [1] = ""ada"", [2] = ""bob"" };
    public int Calls { get; set; }
}
";

    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    [Fact]
    public void ContextFlowsIntoConvertersConditionsAndNestedMappings()
    {
        var output = Run(Prelude + @"
[MapTo(typeof(Rule), Context = typeof(MapContext))]
[MapUsing(typeof(Rule), nameof(Rule.Owner), nameof(ResolveOwner))]
public sealed class RuleDto
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public static string ResolveOwner(RuleDto source, MapContext context) { context.Calls++; return context.Owners[source.OwnerId]; }
}
public sealed class Rule { public int Id { get; set; } public string Owner { get; set; } = """"; }

[MapTo(typeof(Label))]
public sealed class LabelDto { public string Text { get; set; } = """"; }
public sealed class Label { public string Text { get; set; } = """"; }

[MapTo(typeof(Dialplan), Context = typeof(MapContext))]
[MapCondition(typeof(Dialplan), nameof(Dialplan.Name), nameof(ShouldMapName))]
[MapCondition(typeof(Dialplan), nameof(Dialplan.Code), nameof(ShouldMapCode))]
public sealed class DialplanDto
{
    public string Name { get; set; } = """";
    public string Code { get; set; } = """";
    public LabelDto Label { get; set; } = new();
    public List<RuleDto> Rules { get; set; } = new();
    public RuleDto[] Archived { get; set; } = Array.Empty<RuleDto>();
    public HashSet<RuleDto> Extra { get; set; } = new();
    public static bool ShouldMapName(DialplanDto source, MapContext context) => context.Owners.Count == 2;
    public static bool ShouldMapCode(DialplanDto source, Dialplan? destination, MapContext context) => destination?.Code == """";
}
public sealed class Dialplan
{
    public string Name { get; set; } = """";
    public string Code { get; set; } = """";
    public Label Label { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();
    public List<Rule> Archived { get; set; } = new();
    public HashSet<Rule> Extra { get; set; } = new();
}

public static class Scenario
{
    public static string Run()
    {
        var context = new MapContext();
        var dto = new DialplanDto
        {
            Name = ""main"",
            Code = ""c"",
            Label = new LabelDto { Text = ""l"" },
            Rules = { new RuleDto { Id = 1, OwnerId = 1 } },
            Archived = new[] { new RuleDto { Id = 2, OwnerId = 2 } },
            Extra = { new RuleDto { Id = 3, OwnerId = 1 } },
        };

        var fresh = dto.ToDialplan(context);
        var existing = new Dialplan { Code = ""keep"" };
        dto.ToDialplan(existing, context);

        return $""{fresh.Name}|{fresh.Code}|{existing.Code}|{fresh.Label.Text}|{fresh.Rules[0].Owner}|{fresh.Archived[0].Owner}|{fresh.Extra.Single().Owner}|{context.Calls}"";
    }
}
");

        Assert.Equal("main|c|keep|l|ada|bob|ada|6", output);
    }

    [Fact]
    public void ContextFlowsThroughKeyedCollectionsNestedInPlaceAndImplicitConversion()
    {
        var output = Run(Prelude + @"
public sealed class DerivedContext : MapContext { }

[MapTo(typeof(Rule), Context = typeof(MapContext), UpdateNestedInPlace = true)]
[MapUsing(typeof(Rule), nameof(Rule.Owner), nameof(ResolveOwner))]
public sealed class RuleDto
{
    public int Id { get; set; }
    public int OwnerId { get; set; }
    public static string ResolveOwner(RuleDto source, MapContext context) => context.Owners[source.OwnerId];
}
public sealed class Rule { public int Id { get; set; } public string Owner { get; set; } = """"; }

[MapTo(typeof(Dialplan), Context = typeof(DerivedContext), UpdateNestedInPlace = true)]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto
{
    public RuleDto Main { get; set; } = new();
    public List<RuleDto> Rules { get; set; } = new();
}
public sealed class Dialplan { public Rule Main { get; set; } = new(); public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var main = new Rule { Id = 9 };
        var kept = new Rule { Id = 1 };
        var entity = new Dialplan { Main = main, Rules = { kept } };
        var dto = new DialplanDto
        {
            Main = new RuleDto { Id = 9, OwnerId = 2 },
            Rules = { new RuleDto { Id = 1, OwnerId = 1 }, new RuleDto { Id = 5, OwnerId = 2 } },
        };

        dto.ToDialplan(entity, new DerivedContext());

        return $""{ReferenceEquals(entity.Main, main)}:{main.Owner}|{ReferenceEquals(entity.Rules[0], kept)}:{kept.Owner}|{entity.Rules[1].Owner}"";
    }
}
");

        Assert.Equal("True:bob|True:ada|bob", output);
    }

    [Fact]
    public void PolymorphicIncludes_PassContextToDerivedMappings()
    {
        var output = Run(Prelude + @"
[MapTo(typeof(AnimalDto), Context = typeof(MapContext))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Owner), nameof(ResolveOwner))]
public class Animal
{
    public int OwnerId { get; set; }
    public static string ResolveOwner(Animal source, MapContext context) => context.Owners[source.OwnerId];
}

[MapTo(typeof(DogDto), Context = typeof(MapContext))]
[MapUsing(typeof(DogDto), nameof(DogDto.Owner), nameof(ResolveDogOwner))]
public class Dog : Animal
{
    public static string ResolveDogOwner(Dog source, MapContext context) => ""dog of "" + context.Owners[source.OwnerId];
}

public class AnimalDto { public string Owner { get; set; } = """"; }
public class DogDto : AnimalDto { }

public static class Scenario
{
    public static string Run()
    {
        var context = new MapContext();
        Animal dog = new Dog { OwnerId = 2 };
        return $""{dog.ToAnimalDto(context).Owner}|{new Animal { OwnerId = 1 }.ToAnimalDto(context).Owner}"";
    }
}
");

        Assert.Equal("dog of bob|ada", output);
    }

    [Fact]
    public void SelfRecursiveMappingWithMaxDepth_PassesContextDownTheRecursion()
    {
        var output = Run(Prelude + @"
[MapTo(typeof(CategoryDto), Context = typeof(MapContext), MaxDepth = 3)]
[MapUsing(typeof(CategoryDto), nameof(CategoryDto.Owner), nameof(ResolveOwner))]
public sealed class Category
{
    public Category? Parent { get; set; }
    public List<Category> Children { get; set; } = new();
    public static string ResolveOwner(Category source, MapContext context) { context.Calls++; return ""x""; }
}
public sealed class CategoryDto
{
    public CategoryDto? Parent { get; set; }
    public List<CategoryDto> Children { get; set; } = new();
    public string Owner { get; set; } = """";
}

public static class Scenario
{
    public static string Run()
    {
        var context = new MapContext();
        var root = new Category { Children = { new Category { Children = { new Category() } } } };
        root.ToCategoryDto(context);
        return context.Calls.ToString();
    }
}
");

        Assert.Equal("3", output);
    }

    [Fact]
    public void ContextMapping_HasOnlyContextOverloads_AndIsDispatchedOnlyWithAContext()
    {
        var result = GeneratorTestHelper.Run(Prelude + @"
[MapTo(typeof(Rule), Context = typeof(MapContext))]
public sealed class RuleDto { public int Id { get; set; } }
public sealed class Rule { public int Id { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        try
        {
            GeneratedMappings.Map<RuleDto, Rule>(new RuleDto());
            return ""mapped"";
        }
        catch (InvalidOperationException)
        {
            return ""not dispatchable"";
        }
    }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("ToRule(this global::Sample.RuleDto source, global::Sample.MapContext context)", result.GeneratedSource);
        Assert.Contains("ToRule(this global::Sample.RuleDto source, global::Sample.Rule destination, global::Sample.MapContext context)", result.GeneratedSource);
        Assert.DoesNotContain("ToRule(this global::Sample.RuleDto source)", result.GeneratedSource);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM035");
        Assert.Equal("not dispatchable", (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!);
    }

    [Fact]
    public void ContextConverter_IsLeftOutOfProjection_EvenAsConstructorArgument()
    {
        var result = GeneratorTestHelper.Run(Prelude + @"
[MapTo(typeof(RuleView), Context = typeof(MapContext))]
[MapTo(typeof(RuleRecord), Context = typeof(MapContext))]
[MapUsing(typeof(RuleView), nameof(RuleView.Owner), nameof(ResolveOwner))]
[MapUsing(typeof(RuleRecord), nameof(RuleRecord.Owner), nameof(ResolveOwner))]
public sealed class Rule
{
    public int Id { get; set; }
    public static string ResolveOwner(Rule source, MapContext context) => context.Owners[source.Id];
}
public sealed class RuleView { public int Id { get; set; } public string Owner { get; set; } = """"; }
public sealed record RuleRecord(int Id, string Owner);
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Equal(2, result.GeneratorDiagnostics.Count(d => d.Id == "AM034"));
        Assert.Contains("RuleToRuleViewProjection = source => new global::Sample.RuleView { Id = source.Id };", result.GeneratedSource);
        Assert.Contains("RuleToRuleRecordProjection = source => new global::Sample.RuleRecord(source.Id, default(string)!);", result.GeneratedSource);
    }

    [Fact]
    public void ProjectionLeavingOutAConstructorArgument_PassesItsDefault()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;
namespace Sample;
public enum Status { A, B }
[MapTo(typeof(Dto))]
public sealed class Src { public int Id { get; set; } public Status Status { get; set; } }
public sealed record Dto(int Id, string Status);
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM022");
        Assert.Contains("SrcToDtoProjection = source => new global::Sample.Dto(source.Id, default(string)!);", result.GeneratedSource);
    }

    [Fact]
    public void GenerateReverse_CarriesContextOver()
    {
        var result = GeneratorTestHelper.Run(Prelude + @"
[MapTo(typeof(Rule), Context = typeof(MapContext), GenerateReverse = true)]
public sealed class RuleDto { public int Id { get; set; } }
public sealed class Rule { public int Id { get; set; } }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("ToRuleDto(this global::Sample.Rule source, global::Sample.MapContext context)", result.GeneratedSource);
    }

    [Theory]
    [InlineData("", "Context = typeof(MapContext)", "this mapping has no Context")]
    [InlineData("Context = typeof(OtherContext)", "Context = typeof(MapContext)", "isn't implicitly convertible")]
    public void NestedMappingNeedingContext_ReportsAM033(string parentContext, string nestedContext, string expectedReason)
    {
        var result = GeneratorTestHelper.Run(Prelude + $@"
public sealed class OtherContext {{ }}

[MapTo(typeof(Rule), {nestedContext})]
public sealed class RuleDto {{ public int Id {{ get; set; }} }}
public sealed class Rule {{ public int Id {{ get; set; }} }}

[MapTo(typeof(Dialplan){(parentContext.Length > 0 ? ", " + parentContext : "")})]
public sealed class DialplanDto {{ public RuleDto Main {{ get; set; }} = new(); public List<RuleDto> Rules {{ get; set; }} = new(); }}
public sealed class Dialplan {{ public Rule Main {{ get; set; }} = new(); public List<Rule> Rules {{ get; set; }} = new(); }}
");

        var errors = result.GeneratorDiagnostics.Where(d => d.Id == "AM033").ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, d => Assert.Contains(expectedReason, d.GetMessage()));
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void IncludedDerivedMappingNeedingContext_ReportsAM033()
    {
        var result = GeneratorTestHelper.Run(Prelude + @"
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
public class Animal { }

[MapTo(typeof(DogDto), Context = typeof(MapContext))]
public class Dog : Animal { }

public class AnimalDto { }
public class DogDto : AnimalDto { }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM033" && d.GetMessage().Contains("[MapInclude]"));
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void ConverterTakingContextOnMappingWithoutContext_IsNotFound()
    {
        var result = GeneratorTestHelper.Run(Prelude + @"
[MapTo(typeof(Rule))]
[MapUsing(typeof(Rule), nameof(Rule.Owner), nameof(ResolveOwner))]
public sealed class RuleDto
{
    public static string ResolveOwner(RuleDto source, MapContext context) => """";
}
public sealed class Rule { public string Owner { get; set; } = """"; }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM009");
    }
}
