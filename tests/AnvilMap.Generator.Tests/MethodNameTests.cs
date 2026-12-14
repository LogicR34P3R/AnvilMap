using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator.Tests;

public class MethodNameTests
{
    private const string SameNamedDestinations = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Domain { public sealed class DialplanStep { public string Target { get; set; } = """"; } }
namespace Data { public sealed class DialplanStep { public string Target { get; set; } = """"; } }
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
    [MapTo(typeof(Domain.DialplanStep))]
    [MapTo(typeof(Data.DialplanStep))]
    public sealed class Step { public string Target { get; set; } = """"; }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM042");
        var conflict = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM042");
        Assert.Contains("ToDialplanStep()", conflict.GetMessage());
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
    [MapTo(typeof(Domain.DialplanStep))]
    [MapTo(typeof(Data.DialplanStep), MethodName = ""ToDataStep"")]
    public sealed class Step { public string Target { get; set; } = """"; }

    public static class Scenario
    {
        public static string Run()
        {
            var step = new Step { Target = ""t"" };
            var domain = step.ToDialplanStep();
            var data = step.ToDataStep();
            var into = step.ToDataStep(new Data.DialplanStep());
            var projected = new[] { step }.AsQueryable().ProjectToDataStep().Single();
            var dispatched = GeneratedMappings.Map<Step, Data.DialplanStep>(step);
            var mapped = GeneratedMappings.Map<Data.DialplanStep>(step);
            return $""{domain.Target}{data.Target}{into.Target}{projected.Target}{dispatched.Target}{mapped.Target}"";
        }
    }
}
", references, interceptorsEnabled);

        Assert.Equal("tttttt", Run(result));
        Assert.Contains("=> source.ToDataStep();", result.GeneratedSource);
    }

    [Fact]
    public void ReverseMethodName_NamesTheGeneratedReverse()
    {
        var output = Run(GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.DialplanStep), GenerateReverse = true, ReverseMethodName = ""ToSampleStep"")]
    public sealed class Step { public string Target { get; set; } = """"; }

    public static class Scenario
    {
        public static string Run()
            => new Domain.DialplanStep { Target = ""r"" }.ToSampleStep().Target
               + new[] { new Domain.DialplanStep { Target = ""p"" } }.AsQueryable().ProjectToSampleStep().Single().Target;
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
    [MapTo(typeof(Domain.DialplanStep))]
    [MapTo(typeof(Data.DialplanStep), MethodName = ""ToDataStep"")]
    public sealed class Step { public string Target { get; set; } = """"; }

    [MapTo(typeof(PlanDto), UpdateNestedInPlace = true)]
    public sealed class Plan
    {
        public Step First { get; set; } = new();
        public List<Step> Steps { get; set; } = new();
    }

    public sealed class PlanDto
    {
        public Data.DialplanStep First { get; set; } = new();
        public List<Data.DialplanStep> Steps { get; set; } = new();
    }

    public static class Scenario
    {
        public static string Run()
        {
            var plan = new Plan { First = new Step { Target = ""a"" }, Steps = { new Step { Target = ""b"" }, new Step { Target = ""c"" } } };
            var dto = plan.ToPlanDto();
            var existing = new Data.DialplanStep();
            var target = new PlanDto { First = existing };
            plan.ToPlanDto(target);
            var projected = new[] { plan }.AsQueryable().ProjectToPlanDto().Single();
            return $""{dto.First.Target}{string.Concat(dto.Steps.Select(s => s.Target))}|{ReferenceEquals(target.First, existing)}{target.First.Target}|{projected.First.Target}{projected.Steps.Count}"";
        }
    }
}
");

        Assert.Equal("abc|Truea|a2", Run(result));
        Assert.Contains("source.First.ToDataStep()", result.GeneratedSource);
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
    public sealed class Step { public string Target { get; set; } = """"; }

    [MapFrom(typeof(Step), MethodName = ""ToStepView"", GenerateReverse = true, ReverseMethodName = ""ToStepModel"")]
    public sealed class StepView { public string Target { get; set; } = """"; }

    public static class Scenario
    {
        public static string Run()
            => new Step { Target = ""f"" }.ToStepView().ToStepModel().Target;
    }
}
"));

        Assert.Equal("f", output);
    }

    [Theory]
    [InlineData("MethodName = \"to step\"", "MethodName", "to step")]
    [InlineData("MethodName = \"class\"", "MethodName", "class")]
    [InlineData("GenerateReverse = true, ReverseMethodName = \"1st\"", "ReverseMethodName", "1st")]
    public void InvalidMethodName_ReportsAM041AndFallsBackToTheDefault(string arguments, string option, string name)
    {
        var result = GeneratorTestHelper.Run(SameNamedDestinations + $@"
namespace Sample
{{
    [MapTo(typeof(Domain.DialplanStep), {arguments})]
    public sealed class Step {{ public string Target {{ get; set; }} = """"; }}
}}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM041");
        var diagnostic = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM041");
        Assert.Contains($"{option} '{name}'", diagnostic.GetMessage());
        Assert.Contains(option == "MethodName" ? "ToDialplanStep(this global::Sample.Step" : "ToStep(this global::Domain.DialplanStep", result.GeneratedSource);
    }

    [Fact]
    public void ReverseMethodNameWithoutGenerateReverse_ReportsAM043()
    {
        var result = GeneratorTestHelper.Run(SameNamedDestinations + @"
namespace Sample
{
    [MapTo(typeof(Domain.DialplanStep), ReverseMethodName = ""ToSampleStep"")]
    public sealed class Step { public string Target { get; set; } = """"; }
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM043" && d.GetMessage().Contains("ToSampleStep"));
        Assert.DoesNotContain("ToSampleStep", result.GeneratedSource);
    }
}
