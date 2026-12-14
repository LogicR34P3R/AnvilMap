namespace AnvilMap.Generator.Tests;

public class CollectionKeyTests
{
    private const string Types = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Rule))]
public sealed class RuleDto
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
}

public sealed class Rule
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
}
";

    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    private static GeneratorTestResult Generate(string source) => GeneratorTestHelper.Run(source);

    [Fact]
    public void TwoArgOverload_UpdatesMatchedItemsInPlace_AddsNewOnes_RemovesStaleOnes()
    {
        var output = Run(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Rule { Id = 1, Name = ""a"" };
        var entity = new Dialplan { Rules = { kept, new Rule { Id = 2, Name = ""b"" } } };
        var dto = new DialplanDto { Rules = { new RuleDto { Id = 1, Name = ""a2"" }, new RuleDto { Id = 3, Name = ""c"" } } };

        dto.ToDialplan(entity);

        return string.Join("","", entity.Rules.Select(r => $""{r.Id}:{r.Name}:{ReferenceEquals(r, kept)}""));
    }
}
");

        Assert.Equal("1:a2:True,3:c:False", output);
    }

    [Fact]
    public void OnUnmatchedKeep_LeavesUnmatchedDestinationItems()
    {
        var output = Run(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id), OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Dialplan { Rules = { new Rule { Id = 2, Name = ""b"" } } };
        var dto = new DialplanDto { Rules = { new RuleDto { Id = 3, Name = ""c"" } } };

        dto.ToDialplan(entity);

        return string.Join("","", entity.Rules.Select(r => $""{r.Id}:{r.Name}""));
    }
}
");

        Assert.Equal("2:b,3:c", output);
    }

    [Fact]
    public void NullDestinationCollection_IsReplacedWithMappedCollection_AndNullSourceLeavesDestinationAlone()
    {
        var output = Run(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto>? Rules { get; set; } }
public sealed class Dialplan { public List<Rule>? Rules { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var fromNull = new Dialplan();
        new DialplanDto { Rules = new List<RuleDto> { new RuleDto { Id = 1, Name = ""a"" } } }.ToDialplan(fromNull);

        var untouched = new Dialplan { Rules = new List<Rule> { new Rule { Id = 9, Name = ""z"" } } };
        new DialplanDto { Rules = null }.ToDialplan(untouched);

        return $""{fromNull.Rules!.Single().Name}|{untouched.Rules!.Single().Name}"";
    }
}
");

        Assert.Equal("a|z", output);
    }

    [Fact]
    public void InterfaceTypedDestination_AndMapFromDeclaration_AreSupported()
    {
        var output = Run(Types + @"
public sealed class DialplanDto { public RuleDto[] Rules { get; set; } = Array.Empty<RuleDto>(); }

[MapFrom(typeof(DialplanDto))]
[MapCollectionKey(typeof(DialplanDto), nameof(Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class Dialplan { public ICollection<Rule> Rules { get; set; } = new HashSet<Rule>(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Rule { Id = 1, Name = ""a"" };
        var entity = new Dialplan { Rules = { kept } };

        new DialplanDto { Rules = new[] { new RuleDto { Id = 1, Name = ""a2"" } } }.ToDialplan(entity);

        return $""{entity.Rules.Count}:{ReferenceEquals(entity.Rules.Single(), kept)}:{kept.Name}"";
    }
}
");

        Assert.Equal("1:True:a2", output);
    }

    [Fact]
    public void NullableKeys_NullKeyedDestinationItemsAreKept_NullKeyedSourceItemsAreAdded()
    {
        var output = Run(@"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Tag))]
public sealed class TagDto { public string? Code { get; set; } public string Label { get; set; } = """"; }
public sealed class Tag { public string? Code { get; set; } public string Label { get; set; } = """"; }

[MapTo(typeof(Item))]
[MapCollectionKey(typeof(Item), nameof(Item.Tags), nameof(TagDto.Code), nameof(Tag.Code))]
public sealed class ItemDto { public List<TagDto> Tags { get; set; } = new(); }
public sealed class Item { public List<Tag> Tags { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Item { Tags = { new Tag { Code = null, Label = ""orphan"" }, new Tag { Code = ""x"", Label = ""old"" } } };
        var dto = new ItemDto { Tags = { new TagDto { Code = ""x"", Label = ""new"" }, new TagDto { Code = null, Label = ""fresh"" } } };

        dto.ToItem(entity);

        return string.Join("","", entity.Tags.Select(t => $""{t.Code ?? ""null""}:{t.Label}""));
    }
}
");

        Assert.Equal("null:orphan,x:new,null:fresh", output);
    }

    [Fact]
    public void DuplicateKeyInDestination_Throws()
    {
        var output = Run(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Dialplan { Rules = { new Rule { Id = 1 }, new Rule { Id = 1 } } };
        try
        {
            new DialplanDto().ToDialplan(entity);
            return ""no exception"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }
}
");

        Assert.Contains("Duplicate key '1'", output);
    }

    [Fact]
    public void FalseCondition_LeavesCollectionUntouched_AndOneArgOverloadStillBuildsFresh()
    {
        var output = Run(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapCondition(typeof(Dialplan), nameof(Dialplan.Rules), nameof(HasRules))]
public sealed class DialplanDto
{
    public List<RuleDto> Rules { get; set; } = new();
    public static bool HasRules(DialplanDto source) => source.Rules.Count > 0;
}
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Dialplan { Rules = { new Rule { Id = 1, Name = ""a"" } } };
        new DialplanDto().ToDialplan(entity);

        var fresh = new DialplanDto { Rules = { new RuleDto { Id = 5, Name = ""e"" } } }.ToDialplan();

        return $""{entity.Rules.Count}|{fresh.Rules.Single().Name}"";
    }
}
");

        Assert.Equal("1|e", output);
    }

    [Fact]
    public void ProjectionIsUnaffected()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("DialplanDtoToDialplanProjection = source => new global::Sample.Dialplan { Rules = source.Rules.Select(", result.GeneratedSource);
    }

    [Theory]
    [InlineData("public RuleDto[] Rules { get; set; } = System.Array.Empty<RuleDto>();", "public Rule[] Rules { get; set; } = System.Array.Empty<Rule>();", "doesn't support Add and Remove")]
    [InlineData("public List<RuleDto> Rules { get; set; } = new();", "public IEnumerable<Rule> Rules { get; set; } = new List<Rule>();", "doesn't support Add and Remove")]
    [InlineData("public List<Rule> Rules { get; set; } = new();", "public List<Rule> Rules { get; set; } = new();", "copied as-is")]
    [InlineData("public string Rules { get; set; } = \"\";", "public string Rules { get; set; } = \"\";", "isn't a collection")]
    [InlineData("public List<RuleDto> Rules { get; set; } = new();", "public List<Rule> Rules { get; init; } = new();", "init-only")]
    public void InapplicableShapes_ReportAM031(string sourceProperty, string destinationProperty, string expectedReason)
    {
        var result = Generate(Types + $@"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), ""Rules"", ""Id"", ""Id"")]
public sealed class DialplanDto {{ {sourceProperty} }}
public sealed class Dialplan {{ {destinationProperty} }}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
    }

    [Theory]
    [InlineData("\"Missing\"", "\"Id\"", "has no readable property 'Missing'")]
    [InlineData("\"Id\"", "\"Missing\"", "has no readable property 'Missing'")]
    [InlineData("\"Name\"", "\"Id\"", "isn't implicitly convertible")]
    public void InvalidKeyProperties_ReportAM031(string sourceKey, string destinationKey, string expectedReason)
    {
        var result = Generate(Types + $@"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), {sourceKey}, {destinationKey})]
public sealed class DialplanDto {{ public List<RuleDto> Rules {{ get; set; }} = new(); }}
public sealed class Dialplan {{ public List<Rule> Rules {{ get; set; }} = new(); }}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
    }

    [Fact]
    public void UnknownDestinationProperty_ReportsAM031()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), ""Nope"", ""Id"", ""Id"")]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("no settable property"));
    }

    [Fact]
    public void ConverterProperty_ReportsAM031()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapUsing(typeof(Dialplan), nameof(Dialplan.Rules), nameof(Convert))]
public sealed class DialplanDto
{
    public List<RuleDto> Rules { get; set; } = new();
    public static List<Rule> Convert(DialplanDto source) => new();
}
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("[MapUsing]"));
    }

    [Fact]
    public void ElementMappingWithoutTwoArgOverload_ReportsAM031AndFallsBackToReplacement()
    {
        var result = Generate(@"
using System.Collections.Generic;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Rule))]
public sealed class RuleDto { public int Id { get; set; } }
public sealed record Rule(int Id);

[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("element mapping"));
        Assert.DoesNotContain("var existing", result.GeneratedSource);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void ParentMappingWithoutTwoArgOverload_ReportsAM031()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public string Name { get; set; } = """"; public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public string Name { get; init; } = """"; public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("itself has no two-argument overload"));
    }

    private const string StepTypes = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Step))]
public sealed class StepDto
{
    public int TenantId { get; set; }
    public string? Code { get; set; }
    public string Label { get; set; } = """";
}

public sealed class Step
{
    public int TenantId { get; set; }
    public string? Code { get; set; }
    public string Label { get; set; } = """";
}

public sealed class Plan { public List<Step> Steps { get; set; } = new(); }
";

    private const string DescribeSteps = @"
    private static string Describe(Plan plan, Step kept)
        => string.Join("","", plan.Steps.Select(s => $""{s.TenantId}/{s.Code ?? ""null""}:{s.Label}:{ReferenceEquals(s, kept)}""));
";

    [Fact]
    public void CompositeKey_MatchesOnEveryKeyPart()
    {
        var output = Run(StepTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), new[] { nameof(StepDto.TenantId), nameof(StepDto.Code) }, new[] { nameof(Step.TenantId), nameof(Step.Code) })]
public sealed class PlanDto { public List<StepDto> Steps { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Step { TenantId = 1, Code = ""a"", Label = ""old"" };
        var plan = new Plan { Steps = { kept, new Step { TenantId = 2, Code = ""a"", Label = ""stale"" } } };
        var dto = new PlanDto { Steps = { new StepDto { TenantId = 1, Code = ""a"", Label = ""new"" }, new StepDto { TenantId = 3, Code = ""a"", Label = ""added"" } } };

        dto.ToPlan(plan);

        return Describe(plan, kept);
    }
" + DescribeSteps + @"
}
");

        Assert.Equal("1/a:new:True,3/a:added:False", output);
    }

    [Fact]
    public void CompositeKey_WithANullPart_NeverMatches()
    {
        var output = Run(StepTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), new[] { nameof(StepDto.TenantId), nameof(StepDto.Code) }, new[] { nameof(Step.TenantId), nameof(Step.Code) }, OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class PlanDto { public List<StepDto> Steps { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Step { TenantId = 1, Code = null, Label = ""orphan"" };
        var plan = new Plan { Steps = { kept } };
        var dto = new PlanDto { Steps = { new StepDto { TenantId = 1, Code = null, Label = ""fresh"" } } };

        dto.ToPlan(plan);

        return Describe(plan, kept);
    }
" + DescribeSteps + @"
}
");

        Assert.Equal("1/null:orphan:True,1/null:fresh:False", output);
    }

    [Fact]
    public void CompositeKey_DuplicateInDestination_ThrowsWithTheWholeKey()
    {
        var output = Run(StepTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), new[] { nameof(StepDto.TenantId), nameof(StepDto.Code) }, new[] { nameof(Step.TenantId), nameof(Step.Code) })]
public sealed class PlanDto { public List<StepDto> Steps { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var plan = new Plan { Steps = { new Step { TenantId = 1, Code = ""a"" }, new Step { TenantId = 1, Code = ""a"" } } };
        try
        {
            new PlanDto().ToPlan(plan);
            return ""no exception"";
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }
}
");

        Assert.Contains("Duplicate key '(1, a)'", output);
    }

    [Theory]
    [InlineData("new[] { \"TenantId\", \"Code\" }, new[] { \"TenantId\" }", "2 source key properties but 1 destination")]
    [InlineData("new[] { \"TenantId\", \"Missing\" }, new[] { \"TenantId\", \"Code\" }", "has no readable property 'Missing'")]
    [InlineData("new[] { \"TenantId\", \"Label\" }, new[] { \"TenantId\", \"TenantId\" }", "isn't implicitly convertible")]
    public void CompositeKey_InvalidKeys_ReportAM031(string keys, string expectedReason)
    {
        var result = Generate(StepTypes + $@"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), {keys})]
public sealed class PlanDto {{ public List<StepDto> Steps {{ get; set; }} = new(); }}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
    }

    [Fact]
    public void MatchUsing_MatchesWithTheMethod_EachDestinationItemAtMostOnce()
    {
        var output = Run(StepTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), MatchUsing = nameof(IsSameStep))]
public sealed class PlanDto
{
    public List<StepDto> Steps { get; set; } = new();

    internal static bool IsSameStep(StepDto source, Step existing)
        => string.Equals(source.Code, existing.Code, StringComparison.OrdinalIgnoreCase);
}

public static class Scenario
{
    public static string Run()
    {
        var kept = new Step { TenantId = 1, Code = ""ABC"", Label = ""old"" };
        var plan = new Plan { Steps = { kept, new Step { Code = ""gone"", Label = ""stale"" } } };
        var dto = new PlanDto
        {
            Steps =
            {
                new StepDto { TenantId = 1, Code = ""abc"", Label = ""new"" },
                new StepDto { TenantId = 2, Code = ""Abc"", Label = ""second"" },
            }
        };

        dto.ToPlan(plan);

        return Describe(plan, kept);
    }
" + DescribeSteps + @"
}
");

        Assert.Equal("1/abc:new:True,2/Abc:second:False", output);
    }

    [Fact]
    public void MatchUsing_CanTakeTheMappingContext_AndKeepUnmatched()
    {
        var output = Run(StepTypes + @"
public sealed class Ctx { public int Tenant { get; set; } }

[MapTo(typeof(Plan), Context = typeof(Ctx))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), MatchUsing = nameof(IsSameStep), OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class PlanDto
{
    public List<StepDto> Steps { get; set; } = new();

    internal static bool IsSameStep(StepDto source, Step existing, Ctx context)
        => existing.TenantId == context.Tenant && source.Code == existing.Code;
}

public static class Scenario
{
    public static string Run()
    {
        var kept = new Step { TenantId = 7, Code = ""a"", Label = ""old"" };
        var plan = new Plan { Steps = { kept, new Step { TenantId = 8, Code = ""a"", Label = ""other tenant"" } } };
        var dto = new PlanDto { Steps = { new StepDto { TenantId = 7, Code = ""a"", Label = ""new"" } } };

        dto.ToPlan(plan, new Ctx { Tenant = 7 });

        return Describe(plan, kept);
    }
" + DescribeSteps + @"
}
");

        Assert.Equal("7/a:new:True,8/a:other tenant:False", output);
    }

    [Fact]
    public void MatchUsing_OnAConfigurationClass_IsLookedUpThere()
    {
        var output = Run(StepTypes + @"
public sealed class PlanDto { public List<StepDto> Steps { get; set; } = new(); }

[MapBetween(typeof(PlanDto), typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), MatchUsing = nameof(IsSameStep))]
internal static class PlanMap
{
    internal static bool IsSameStep(StepDto source, Step existing) => source.TenantId == existing.TenantId;
}

public static class Scenario
{
    public static string Run()
    {
        var kept = new Step { TenantId = 1, Label = ""old"" };
        var plan = new Plan { Steps = { kept } };
        new PlanDto { Steps = { new StepDto { TenantId = 1, Code = ""x"", Label = ""new"" } } }.ToPlan(plan);
        return Describe(plan, kept);
    }
" + DescribeSteps + @"
}
");

        Assert.Equal("1/x:new:True", output);
    }

    [Theory]
    [InlineData("MatchUsing = \"Missing\"", "no static bool method 'Missing(Sample.StepDto, Sample.Step)'")]
    [InlineData("MatchUsing = nameof(WrongSignature)", "no static bool method 'WrongSignature")]
    [InlineData("OnUnmatched = UnmatchedItemBehavior.Keep", "names no key properties and no MatchUsing method")]
    public void MatchUsing_Invalid_ReportsAM031(string arguments, string expectedReason)
    {
        var result = Generate(StepTypes + $@"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), {arguments})]
public sealed class PlanDto
{{
    public List<StepDto> Steps {{ get; set; }} = new();
    internal static bool WrongSignature(StepDto source) => true;
}}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void MatchUsing_TogetherWithKeys_ReportsAM031()
    {
        var result = Generate(StepTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), nameof(StepDto.Code), nameof(Step.Code), MatchUsing = nameof(IsSameStep))]
public sealed class PlanDto
{
    public List<StepDto> Steps { get; set; } = new();
    internal static bool IsSameStep(StepDto source, Step existing) => true;
}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("both key properties and MatchUsing"));
    }

    [Fact]
    public void MatchUsing_PrivateMethod_ReportsAM038()
    {
        var result = Generate(StepTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Steps), MatchUsing = nameof(IsSameStep))]
public sealed class PlanDto
{
    public List<StepDto> Steps { get; set; } = new();
    private static bool IsSameStep(StepDto source, Step existing) => true;
}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM038" && d.GetMessage().Contains("IsSameStep"));
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void IgnoredProperty_ReportsAM012_AndDuplicateKey_ReportsAM017()
    {
        var ignored = Generate(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { [MapIgnore] public List<Rule> Rules { get; set; } = new(); }
");
        Assert.Contains(ignored.GeneratorDiagnostics, d => d.Id == "AM012" && d.GetMessage().Contains("[MapCollectionKey]"));

        var duplicate = Generate(Types + @"
[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }
");
        Assert.Contains(duplicate.GeneratorDiagnostics, d => d.Id == "AM017" && d.GetMessage().Contains("[MapCollectionKey]"));
    }
}
