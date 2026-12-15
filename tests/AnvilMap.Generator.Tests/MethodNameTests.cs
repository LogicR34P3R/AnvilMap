using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator.Tests;

public class MethodNameTests
{
    private const string SameNamedDestinations = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Domain { public sealed class BoardEntry { public string Target { get; set; } = """"; } }
namespace Data { public sealed class BoardEntry { public string Target { get; set; } = """"; } }
";

    private static string Run(GeneratorTestResult result)
    {
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    [Fact]
    public void SameSourceToTwoSameNamedDestinations_WithoutMethodName_ReportsAM042InsteadOfCS0111()
    {
        var result = GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.BoardEntry))]
    [MapTo(typeof(Data.BoardEntry))]
    public sealed class Entry { public string Target { get; set; } = """"; }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM042");
        var conflict = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM042");
        Assert.Contains("ToBoardEntry()", conflict.GetMessage());
        Assert.Contains("MethodName", conflict.GetMessage());
        Assert.NotEqual(Location.None, conflict.Location);
    }

    [Fact]
    public void MethodName_DistinguishesSameNamedDestinations_ForMethodsProjectionsDispatcherAndInterceptors()
    {
        var references = GeneratorTestHelper.PlatformReferences
            .Append(MetadataReference.CreateFromFile(typeof(MapToAttribute).Assembly.Location))
            .ToArray();
        var interceptorsEnabled = new CSharpParseOptions(LanguageVersion.CSharp14)
            .WithFeatures(new[] { new KeyValuePair<string, string>("InterceptorsNamespaces", "AnvilMap") });

        var result = GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.BoardEntry))]
    [MapTo(typeof(Data.BoardEntry), MethodName = ""ToDataEntry"")]
    public sealed class Entry { public string Target { get; set; } = """"; }

    public static class Scenario
    {
        public static string Run()
        {
            var entry = new Entry { Target = ""t"" };
            var domain = entry.ToBoardEntry();
            var data = entry.ToDataEntry();
            var into = entry.ToDataEntry(new Data.BoardEntry());
            var projected = new[] { entry }.AsQueryable().ProjectToDataEntry().Single();
            var dispatched = GeneratedMappings.Map<Entry, Data.BoardEntry>(entry);
            var mapped = GeneratedMappings.Map<Data.BoardEntry>(entry);
            return $""{domain.Target}{data.Target}{into.Target}{projected.Target}{dispatched.Target}{mapped.Target}"";
        }
    }
}
", references, interceptorsEnabled);

        Assert.Equal("tttttt", Run(result));
        Assert.Contains("=> source.ToDataEntry();", result.GeneratedSource);
    }

    [Fact]
    public void ReverseMethodName_NamesTheGeneratedReverse()
    {
        var output = Run(GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.BoardEntry), GenerateReverse = true, ReverseMethodName = ""ToSampleEntry"")]
    public sealed class Entry { public string Target { get; set; } = """"; }

    public static class Scenario
    {
        public static string Run()
            => new Domain.BoardEntry { Target = ""r"" }.ToSampleEntry().Target
               + new[] { new Domain.BoardEntry { Target = ""p"" } }.AsQueryable().ProjectToSampleEntry().Single().Target;
    }
}
"));

        Assert.Equal("rp", output);
    }

    [Fact]
    public void NestedAndElementProperties_CallTheCustomNamedMapping()
    {
        var result = GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.BoardEntry))]
    [MapTo(typeof(Data.BoardEntry), MethodName = ""ToDataEntry"")]
    public sealed class Entry { public string Target { get; set; } = """"; }

    [MapTo(typeof(PlanDto), UpdateNestedInPlace = true)]
    public sealed class Plan
    {
        public Entry First { get; set; } = new();
        public List<Entry> Entries { get; set; } = new();
    }

    public sealed class PlanDto
    {
        public Data.BoardEntry First { get; set; } = new();
        public List<Data.BoardEntry> Entries { get; set; } = new();
    }

    public static class Scenario
    {
        public static string Run()
        {
            var plan = new Plan { First = new Entry { Target = ""a"" }, Entries = { new Entry { Target = ""b"" }, new Entry { Target = ""c"" } } };
            var dto = plan.ToPlanDto();
            var existing = new Data.BoardEntry();
            var target = new PlanDto { First = existing };
            plan.ToPlanDto(target);
            var projected = new[] { plan }.AsQueryable().ProjectToPlanDto().Single();
            return $""{dto.First.Target}{string.Concat(dto.Entries.Select(s => s.Target))}|{ReferenceEquals(target.First, existing)}{target.First.Target}|{projected.First.Target}{projected.Entries.Count}"";
        }
    }
}
");

        Assert.Equal("abc|Truea|a2", Run(result));
        Assert.Contains("source.First.ToDataEntry()", result.GeneratedSource);
    }

    [Fact]
    public void MapInclude_CallsTheDerivedMappingByItsCustomName()
    {
        var output = Run(GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample
{
    public class Animal { public string Name { get; set; } = """"; }
    public class Dog : Animal { public string Breed { get; set; } = """"; }
    public class AnimalDto { public string Name { get; set; } = """"; }
    public class DogDto : AnimalDto { public string Breed { get; set; } = """"; }

    [MapBetween(typeof(Animal), typeof(AnimalDto))]
    [MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
    internal static class AnimalMap { }

    [MapBetween(typeof(Dog), typeof(DogDto), MethodName = ""ToDogView"")]
    internal static class DogMap { }

    public static class Scenario
    {
        public static string Run()
        {
            Animal animal = new Dog { Name = ""rex"", Breed = ""lab"" };
            var viaBase = (DogDto)animal.ToAnimalDto();
            var viaDispatcher = (DogDto)GeneratedMappings.Map<AnimalDto>(animal);
            return viaBase.Breed + viaDispatcher.Breed;
        }
    }
}
"));

        Assert.Equal("lablab", output);
    }

    [Fact]
    public void MapFrom_MethodName_IsUsed()
    {
        var output = Run(GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    public sealed class Entry { public string Target { get; set; } = """"; }

    [MapFrom(typeof(Entry), MethodName = ""ToEntryView"", GenerateReverse = true, ReverseMethodName = ""ToEntryModel"")]
    public sealed class EntryView { public string Target { get; set; } = """"; }

    public static class Scenario
    {
        public static string Run()
            => new Entry { Target = ""f"" }.ToEntryView().ToEntryModel().Target;
    }
}
"));

        Assert.Equal("f", output);
    }

    [Theory]
    [InlineData("MethodName = \"to entry\"", "MethodName", "to entry")]
    [InlineData("MethodName = \"class\"", "MethodName", "class")]
    [InlineData("GenerateReverse = true, ReverseMethodName = \"1st\"", "ReverseMethodName", "1st")]
    public void InvalidMethodName_ReportsAM041AndFallsBackToTheDefault(string arguments, string option, string name)
    {
        var result = GeneratorTestHelper.Run(SameNamedDestinations + $@"
namespace Sample
{{
    [MapTo(typeof(Domain.BoardEntry), {arguments})]
    public sealed class Entry {{ public string Target {{ get; set; }} = """"; }}
}}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM041");
        var diagnostic = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM041");
        Assert.Contains($"{option} '{name}'", diagnostic.GetMessage());
        Assert.Contains(option == "MethodName" ? "ToBoardEntry(this global::Sample.Entry" : "ToEntry(this global::Domain.BoardEntry", result.GeneratedSource);
    }

    [Fact]
    public void ReverseMethodNameWithoutGenerateReverse_ReportsAM043()
    {
        var result = GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.BoardEntry), ReverseMethodName = ""ToSampleEntry"")]
    public sealed class Entry { public string Target { get; set; } = """"; }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM043" && d.GetMessage().Contains("ToSampleEntry"));
        Assert.DoesNotContain("ToSampleEntry", result.GeneratedSource);
    }
}
