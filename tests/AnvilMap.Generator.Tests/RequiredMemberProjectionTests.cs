using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class RequiredMemberProjectionTests
{
    private const string Model = @"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class Ctx { public string Prefix { get; set; } = ""step:""; }

[MapTo(typeof(FlowView), Context = typeof(Ctx))]
[MapUsing(typeof(FlowView), nameof(FlowView.Steps), nameof(ToSteps))]
public sealed class Flow
{
    public int Id { get; set; }
    public List<int> Steps { get; set; } = new();

    public static List<string> ToSteps(Flow source, Ctx context) => source.Steps.Select(s => context.Prefix + s).ToList();
}

public sealed class FlowView
{
    public int Id { get; set; }
    public required List<string> Steps { get; set; }
}
";

    private static string Invoke(GeneratorTestResult result, string method)
        => (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod(method)!.Invoke(null, null)!;

    private static void AssertCompiles(GeneratorTestResult result)
    {
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.DoesNotContain(result.CompilationDiagnostics, d => d.Id == "CS9035");
    }

    [Fact]
    public void RequiredPropertyWithContextConverter_SkipsTheProjectionWithAM047_AndTheMapperStillSetsIt()
    {
        var result = GeneratorTestHelper.Run(Model + @"
public static class Scenario
{
    public static string Mapped() => string.Join("","", new Flow { Steps = { 1, 2 } }.ToFlowView(new Ctx()).Steps);
}
");

        AssertCompiles(result);
        var warning = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM047");
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("required property 'Steps' can't be set in a projection, because its [MapUsing] converter takes the mapping context", warning.GetMessage());
        Assert.DoesNotContain("ProjectToFlowView", result.GeneratedSource);
        Assert.Equal("step:1,step:2", Invoke(result, "Mapped"));
    }

    [Fact]
    public void RequiredPropertyWithProjectUsing_IsProjected()
    {
        var result = GeneratorTestHelper.Run(Model.Replace(
            "[MapUsing(typeof(FlowView), nameof(FlowView.Steps), nameof(ToSteps))]",
            "[MapUsing(typeof(FlowView), nameof(FlowView.Steps), nameof(ToSteps), ProjectUsing = nameof(ToStepsSql))]")
            .Replace(
                "    public static List<string> ToSteps(",
                "    public static List<string> ToStepsSql(Flow source) => source.Steps.Select(s => \"sql:\" + s).ToList();\n    public static List<string> ToSteps(") + @"
public static class Scenario
{
    public static string Projected() => string.Join("","", new[] { new Flow { Steps = { 1 } } }.AsQueryable().ProjectToFlowView().Single().Steps);
}
");

        AssertCompiles(result);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM047");
        Assert.Equal("sql:1", Invoke(result, "Projected"));
    }

    [Fact]
    public void ParentWithOptionalNestedProperty_KeepsItsProjectionWithoutIt()
    {
        var result = GeneratorTestHelper.Run(Model + @"
[MapTo(typeof(ProjectView), Context = typeof(Ctx))]
public sealed class Project
{
    public string Name { get; set; } = """";
    public Flow? Flow { get; set; }
}

public sealed class ProjectView
{
    public string Name { get; set; } = """";
    public FlowView? Flow { get; set; }
}

public static class Scenario
{
    public static string Projected()
    {
        var view = new[] { new Project { Name = ""p"", Flow = new Flow() } }.AsQueryable().ProjectToProjectView().Single();
        return view.Name + ""/"" + (view.Flow is null ? ""null"" : ""set"");
    }
}
");

        AssertCompiles(result);
        var info = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM048");
        Assert.Contains("Property 'Flow' on 'Sample.Project' -> 'Sample.ProjectView'", info.GetMessage());
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM002");
        Assert.Equal("p/null", Invoke(result, "Projected"));
    }

    [Fact]
    public void ParentWithRequiredNestedProperty_IsNotProjectedEither()
    {
        var result = GeneratorTestHelper.Run(Model + @"
[MapTo(typeof(ProjectView), Context = typeof(Ctx))]
public sealed class Project
{
    public List<Flow> Flows { get; set; } = new();
}

public sealed class ProjectView
{
    public required List<FlowView> Flows { get; set; }
}
");

        AssertCompiles(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM047" && d.GetMessage().Contains("'Sample.Project' -> 'Sample.ProjectView'") && d.GetMessage().Contains("required property 'Flows'"));
        Assert.DoesNotContain("ProjectToProjectView", result.GeneratedSource);
    }

    [Fact]
    public void StrictProjection_ReportsAM046()
    {
        var result = GeneratorTestHelper.Run(Model.Replace(
            "[MapTo(typeof(FlowView), Context = typeof(Ctx))]",
            "[MapTo(typeof(FlowView), Context = typeof(Ctx), StrictProjection = true)]"));

        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM046");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("required property 'Steps'", error.GetMessage());
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM047");
    }

    [Fact]
    public void InMemoryMapper_SetsRequiredMembersOfEveryKind()
    {
        var result = GeneratorTestHelper.Run(@"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public enum Kind { A, B }

public sealed class Ctx { public string Suffix { get; set; } = ""!""; }

[MapTo(typeof(PartDto))]
public sealed class Part { public string Name { get; set; } = """"; }

public sealed class PartDto { public required string Name { get; set; } }

[MapTo(typeof(WholeDto), Context = typeof(Ctx))]
[MapUsing(typeof(WholeDto), nameof(WholeDto.Label), nameof(ToLabel))]
public sealed class Whole
{
    public int Id { get; set; }
    public Kind Kind { get; set; }
    public Part Main { get; set; } = new();
    public List<Part> Parts { get; set; } = new();

    public static string ToLabel(Whole source, Ctx context) => ""w"" + source.Id + context.Suffix;
}

public sealed class WholeDto
{
    public required int Id { get; set; }
    public required string Kind { get; set; }
    public required PartDto Main { get; set; }
    public required List<PartDto> Parts { get; set; }
    public required string Label { get; set; }
}

public static class Scenario
{
    public static string Mapped()
    {
        var dto = new Whole { Id = 7, Kind = Kind.B, Main = new Part { Name = ""m"" }, Parts = { new Part { Name = ""p"" } } }.ToWholeDto(new Ctx());
        return $""{dto.Id}/{dto.Kind}/{dto.Main.Name}/{string.Join("","", dto.Parts.Select(p => p.Name))}/{dto.Label}"";
    }
}
");

        AssertCompiles(result);
        Assert.Equal("7/B/m/p/w7!", Invoke(result, "Mapped"));
    }
}
