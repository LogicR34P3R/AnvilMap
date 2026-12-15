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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Rule { Id = 1, Name = ""a"" };
        var entity = new Board { Rules = { kept, new Rule { Id = 2, Name = ""b"" } } };
        var dto = new BoardDto { Rules = { new RuleDto { Id = 1, Name = ""a2"" }, new RuleDto { Id = 3, Name = ""c"" } } };

        dto.ToBoard(entity);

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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id), OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Board { Rules = { new Rule { Id = 2, Name = ""b"" } } };
        var dto = new BoardDto { Rules = { new RuleDto { Id = 3, Name = ""c"" } } };

        dto.ToBoard(entity);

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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto>? Rules { get; set; } }
public sealed class Board { public List<Rule>? Rules { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var fromNull = new Board();
        new BoardDto { Rules = new List<RuleDto> { new RuleDto { Id = 1, Name = ""a"" } } }.ToBoard(fromNull);

        var untouched = new Board { Rules = new List<Rule> { new Rule { Id = 9, Name = ""z"" } } };
        new BoardDto { Rules = null }.ToBoard(untouched);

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
public sealed class BoardDto { public RuleDto[] Rules { get; set; } = Array.Empty<RuleDto>(); }

[MapFrom(typeof(BoardDto))]
[MapCollectionKey(typeof(BoardDto), nameof(Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class Board { public ICollection<Rule> Rules { get; set; } = new HashSet<Rule>(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Rule { Id = 1, Name = ""a"" };
        var entity = new Board { Rules = { kept } };

        new BoardDto { Rules = new[] { new RuleDto { Id = 1, Name = ""a2"" } } }.ToBoard(entity);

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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Board { Rules = { new Rule { Id = 1 }, new Rule { Id = 1 } } };
        try
        {
            new BoardDto().ToBoard(entity);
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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapCondition(typeof(Board), nameof(Board.Rules), nameof(HasRules))]
public sealed class BoardDto
{
    public List<RuleDto> Rules { get; set; } = new();
    public static bool HasRules(BoardDto source) => source.Rules.Count > 0;
}
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Board { Rules = { new Rule { Id = 1, Name = ""a"" } } };
        new BoardDto().ToBoard(entity);

        var fresh = new BoardDto { Rules = { new RuleDto { Id = 5, Name = ""e"" } } }.ToBoard();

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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains("BoardDtoToBoardProjection = source => new global::Sample.Board { Rules = source.Rules.Select(", result.GeneratedSource);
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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), ""Rules"", ""Id"", ""Id"")]
public sealed class BoardDto {{ {sourceProperty} }}
public sealed class Board {{ {destinationProperty} }}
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
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), {sourceKey}, {destinationKey})]
public sealed class BoardDto {{ public List<RuleDto> Rules {{ get; set; }} = new(); }}
public sealed class Board {{ public List<Rule> Rules {{ get; set; }} = new(); }}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
    }

    [Fact]
    public void UnknownDestinationProperty_ReportsAM031()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), ""Nope"", ""Id"", ""Id"")]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("no settable property"));
    }

    [Fact]
    public void ConverterProperty_ReportsAM031()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapUsing(typeof(Board), nameof(Board.Rules), nameof(Convert))]
public sealed class BoardDto
{
    public List<RuleDto> Rules { get; set; } = new();
    public static List<Rule> Convert(BoardDto source) => new();
}
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }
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

[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("element mapping"));
        Assert.DoesNotContain("var existing", result.GeneratedSource);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void ParentMappingWithoutTwoArgOverload_ReportsAM031()
    {
        var result = Generate(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public string Name { get; set; } = """"; public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public string Name { get; init; } = """"; public List<Rule> Rules { get; set; } = new(); }
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("itself has no two-argument overload"));
    }

    private const string EntryTypes = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Entry))]
public sealed class EntryDto
{
    public int TenantId { get; set; }
    public string? Code { get; set; }
    public string Label { get; set; } = """";
}

public sealed class Entry
{
    public int TenantId { get; set; }
    public string? Code { get; set; }
    public string Label { get; set; } = """";
}

public sealed class Plan { public List<Entry> Entries { get; set; } = new(); }
";

    private const string DescribeEntries = @"
    private static string Describe(Plan plan, Entry kept)
        => string.Join("","", plan.Entries.Select(s => $""{s.TenantId}/{s.Code ?? ""null""}:{s.Label}:{ReferenceEquals(s, kept)}""));
";

    [Fact]
    public void CompositeKey_MatchesOnEveryKeyPart()
    {
        var output = Run(EntryTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), new[] { nameof(EntryDto.TenantId), nameof(EntryDto.Code) }, new[] { nameof(Entry.TenantId), nameof(Entry.Code) })]
public sealed class PlanDto { public List<EntryDto> Entries { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Entry { TenantId = 1, Code = ""a"", Label = ""old"" };
        var plan = new Plan { Entries = { kept, new Entry { TenantId = 2, Code = ""a"", Label = ""stale"" } } };
        var dto = new PlanDto { Entries = { new EntryDto { TenantId = 1, Code = ""a"", Label = ""new"" }, new EntryDto { TenantId = 3, Code = ""a"", Label = ""added"" } } };

        dto.ToPlan(plan);

        return Describe(plan, kept);
    }
" + DescribeEntries + @"
}
");

        Assert.Equal("1/a:new:True,3/a:added:False", output);
    }

    [Fact]
    public void CompositeKey_WithANullPart_NeverMatches()
    {
        var output = Run(EntryTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), new[] { nameof(EntryDto.TenantId), nameof(EntryDto.Code) }, new[] { nameof(Entry.TenantId), nameof(Entry.Code) }, OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class PlanDto { public List<EntryDto> Entries { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var kept = new Entry { TenantId = 1, Code = null, Label = ""orphan"" };
        var plan = new Plan { Entries = { kept } };
        var dto = new PlanDto { Entries = { new EntryDto { TenantId = 1, Code = null, Label = ""fresh"" } } };

        dto.ToPlan(plan);

        return Describe(plan, kept);
    }
" + DescribeEntries + @"
}
");

        Assert.Equal("1/null:orphan:True,1/null:fresh:False", output);
    }

    [Fact]
    public void CompositeKey_DuplicateInDestination_ThrowsWithTheWholeKey()
    {
        var output = Run(EntryTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), new[] { nameof(EntryDto.TenantId), nameof(EntryDto.Code) }, new[] { nameof(Entry.TenantId), nameof(Entry.Code) })]
public sealed class PlanDto { public List<EntryDto> Entries { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var plan = new Plan { Entries = { new Entry { TenantId = 1, Code = ""a"" }, new Entry { TenantId = 1, Code = ""a"" } } };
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
        var result = Generate(EntryTypes + $@"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), {keys})]
public sealed class PlanDto {{ public List<EntryDto> Entries {{ get; set; }} = new(); }}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
    }

    [Fact]
    public void MatchUsing_MatchesWithTheMethod_EachDestinationItemAtMostOnce()
    {
        var output = Run(EntryTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), MatchUsing = nameof(IsSameEntry))]
public sealed class PlanDto
{
    public List<EntryDto> Entries { get; set; } = new();

    internal static bool IsSameEntry(EntryDto source, Entry existing)
        => string.Equals(source.Code, existing.Code, StringComparison.OrdinalIgnoreCase);
}

public static class Scenario
{
    public static string Run()
    {
        var kept = new Entry { TenantId = 1, Code = ""ABC"", Label = ""old"" };
        var plan = new Plan { Entries = { kept, new Entry { Code = ""gone"", Label = ""stale"" } } };
        var dto = new PlanDto
        {
            Entries =
            {
                new EntryDto { TenantId = 1, Code = ""abc"", Label = ""new"" },
                new EntryDto { TenantId = 2, Code = ""Abc"", Label = ""second"" },
            }
        };

        dto.ToPlan(plan);

        return Describe(plan, kept);
    }
" + DescribeEntries + @"
}
");

        Assert.Equal("1/abc:new:True,2/Abc:second:False", output);
    }

    [Fact]
    public void MatchUsing_CanTakeTheMappingContext_AndKeepUnmatched()
    {
        var output = Run(EntryTypes + @"
public sealed class Ctx { public int Tenant { get; set; } }

[MapTo(typeof(Plan), Context = typeof(Ctx))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), MatchUsing = nameof(IsSameEntry), OnUnmatched = UnmatchedItemBehavior.Keep)]
public sealed class PlanDto
{
    public List<EntryDto> Entries { get; set; } = new();

    internal static bool IsSameEntry(EntryDto source, Entry existing, Ctx context)
        => existing.TenantId == context.Tenant && source.Code == existing.Code;
}

public static class Scenario
{
    public static string Run()
    {
        var kept = new Entry { TenantId = 7, Code = ""a"", Label = ""old"" };
        var plan = new Plan { Entries = { kept, new Entry { TenantId = 8, Code = ""a"", Label = ""other tenant"" } } };
        var dto = new PlanDto { Entries = { new EntryDto { TenantId = 7, Code = ""a"", Label = ""new"" } } };

        dto.ToPlan(plan, new Ctx { Tenant = 7 });

        return Describe(plan, kept);
    }
" + DescribeEntries + @"
}
");

        Assert.Equal("7/a:new:True,8/a:other tenant:False", output);
    }

    [Fact]
    public void MatchUsing_OnAConfigurationClass_IsLookedUpThere()
    {
        var output = Run(EntryTypes + @"
public sealed class PlanDto { public List<EntryDto> Entries { get; set; } = new(); }

[MapBetween(typeof(PlanDto), typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), MatchUsing = nameof(IsSameEntry))]
internal static class PlanMap
{
    internal static bool IsSameEntry(EntryDto source, Entry existing) => source.TenantId == existing.TenantId;
}

public static class Scenario
{
    public static string Run()
    {
        var kept = new Entry { TenantId = 1, Label = ""old"" };
        var plan = new Plan { Entries = { kept } };
        new PlanDto { Entries = { new EntryDto { TenantId = 1, Code = ""x"", Label = ""new"" } } }.ToPlan(plan);
        return Describe(plan, kept);
    }
" + DescribeEntries + @"
}
");

        Assert.Equal("1/x:new:True", output);
    }

    [Theory]
    [InlineData("MatchUsing = \"Missing\"", "no static bool method 'Missing(Sample.EntryDto, Sample.Entry)'")]
    [InlineData("MatchUsing = nameof(WrongSignature)", "no static bool method 'WrongSignature")]
    [InlineData("OnUnmatched = UnmatchedItemBehavior.Keep", "names no key properties and no MatchUsing method")]
    public void MatchUsing_Invalid_ReportsAM031(string arguments, string expectedReason)
    {
        var result = Generate(EntryTypes + $@"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), {arguments})]
public sealed class PlanDto
{{
    public List<EntryDto> Entries {{ get; set; }} = new();
    internal static bool WrongSignature(EntryDto source) => true;
}}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains(expectedReason));
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void MatchUsing_TogetherWithKeys_ReportsAM031()
    {
        var result = Generate(EntryTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), nameof(EntryDto.Code), nameof(Entry.Code), MatchUsing = nameof(IsSameEntry))]
public sealed class PlanDto
{
    public List<EntryDto> Entries { get; set; } = new();
    internal static bool IsSameEntry(EntryDto source, Entry existing) => true;
}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM031" && d.GetMessage().Contains("both key properties and MatchUsing"));
    }

    [Fact]
    public void MatchUsing_PrivateMethod_ReportsAM038()
    {
        var result = Generate(EntryTypes + @"
[MapTo(typeof(Plan))]
[MapCollectionKey(typeof(Plan), nameof(Plan.Entries), MatchUsing = nameof(IsSameEntry))]
public sealed class PlanDto
{
    public List<EntryDto> Entries { get; set; } = new();
    private static bool IsSameEntry(EntryDto source, Entry existing) => true;
}
");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM038" && d.GetMessage().Contains("IsSameEntry"));
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void IgnoredProperty_ReportsAM012_AndDuplicateKey_ReportsAM017()
    {
        var ignored = Generate(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { [MapIgnore] public List<Rule> Rules { get; set; } = new(); }
");
        Assert.Contains(ignored.GeneratorDiagnostics, d => d.Id == "AM012" && d.GetMessage().Contains("[MapCollectionKey]"));

        var duplicate = Generate(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }
");
        Assert.Contains(duplicate.GeneratorDiagnostics, d => d.Id == "AM017" && d.GetMessage().Contains("[MapCollectionKey]"));
    }

    private const string NullSourceScenario = @"
public sealed class Board { public List<Rule>? Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var rules = new List<Rule> { new Rule { Id = 1 }, new Rule { Id = 2 } };
        var entity = new Board { Rules = rules };
        new BoardDto { Rules = null }.ToBoard(entity);

        var empty = new Board { Rules = null };
        new BoardDto { Rules = null }.ToBoard(empty);

        return $""{ReferenceEquals(entity.Rules, rules)}:{entity.Rules!.Count}:{(empty.Rules is null ? ""null"" : ""set"")}"";
    }
}
";

    [Theory]
    [InlineData("nameof(RuleDto.Id), nameof(Rule.Id), OnNullSource = NullSourceBehavior.TreatAsEmpty", "True:0:null")]
    [InlineData("MatchUsing = nameof(BoardDto.Same), OnNullSource = NullSourceBehavior.TreatAsEmpty", "True:0:null")]
    [InlineData("nameof(RuleDto.Id), nameof(Rule.Id), OnNullSource = NullSourceBehavior.TreatAsEmpty, OnUnmatched = UnmatchedItemBehavior.Keep", "True:2:null")]
    [InlineData("nameof(RuleDto.Id), nameof(Rule.Id)", "True:2:null")]
    public void NullSourceCollection_FollowsOnNullSource(string keyArguments, string expected)
    {
        var output = Run(Types + $@"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), {keyArguments})]
public sealed class BoardDto
{{
    public List<RuleDto>? Rules {{ get; set; }}
    internal static bool Same(RuleDto source, Rule existing) => source.Id == existing.Id;
}}
" + NullSourceScenario);

        Assert.Equal(expected, output);
    }

    [Fact]
    public void OnNullSourceTreatAsEmpty_WinsOverSkipNullSourceValues()
    {
        var output = Run(Types + @"
[MapTo(typeof(Board), SkipNullSourceValues = true)]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id), OnNullSource = NullSourceBehavior.TreatAsEmpty)]
public sealed class BoardDto { public List<RuleDto>? Rules { get; set; } }
" + NullSourceScenario);

        Assert.Equal("True:0:null", output);
    }

    [Fact]
    public void OnNullSourceTreatAsEmpty_WithNonNullableSourceAndAnUnmatchedNullAtRuntime_ClearsInsteadOfThrowing()
    {
        var output = Run(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id), OnNullSource = NullSourceBehavior.TreatAsEmpty)]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
" + NullSourceScenario.Replace("new BoardDto { Rules = null }", "new BoardDto { Rules = null! }"));

        Assert.Equal("True:0:null", output);
    }

    private const string DuplicateScenario = @"
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var a = new Rule { Id = 0, Name = ""a"" };
        var b = new Rule { Id = 0, Name = ""b"" };
        var c = new Rule { Id = 5, Name = ""c"" };
        var d = new Rule { Id = 5, Name = ""d"" };
        var entity = new Board { Rules = { a, b, c, d } };
        var dto = new BoardDto
        {
            Rules =
            {
                new RuleDto { Id = 5, Name = ""x"" },
                new RuleDto { Id = 0, Name = ""y"" },
                new RuleDto { Id = 0, Name = ""z"" },
                new RuleDto { Id = 0, Name = ""w"" },
            }
        };

        dto.ToBoard(entity);

        string Which(Rule r) => ReferenceEquals(r, a) ? ""a"" : ReferenceEquals(r, b) ? ""b"" : ReferenceEquals(r, c) ? ""c"" : ReferenceEquals(r, d) ? ""d"" : ""new"";
        return string.Join("","", entity.Rules.Select(r => $""{Which(r)}={r.Id}:{r.Name}""));
    }
}
";

    [Theory]
    [InlineData("nameof(RuleDto.Id), nameof(Rule.Id), DuplicateKeys = DuplicateKeyBehavior.MatchInOrder")]
    [InlineData("MatchUsing = nameof(BoardDto.Same)")]
    public void DuplicateKeys_MatchInCollectionOrder_KeepRetainedOrder_AndAppendNewItems(string keyArguments)
    {
        var output = Run(Types + $@"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), {keyArguments})]
public sealed class BoardDto
{{
    public List<RuleDto> Rules {{ get; set; }} = new();
    internal static bool Same(RuleDto source, Rule existing) => source.Id == existing.Id;
}}
" + DuplicateScenario);

        Assert.Equal("a=0:y,b=0:z,c=5:x,new=0:w", output);
    }

    [Fact]
    public void DuplicateDestinationKeys_ThrowByDefault()
    {
        var output = Run(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
" + DuplicateScenario.Replace("dto.ToBoard(entity);", "try { dto.ToBoard(entity); } catch (InvalidOperationException ex) { return ex.Message; }"));

        Assert.Equal("Duplicate key '0' in destination collection 'Rules'.", output);
    }

    [Fact]
    public void NullSourceElement_ThrowsNullReferenceException()
    {
        var output = Run(Types + @"
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto?> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        try
        {
            new BoardDto { Rules = { null } }.ToBoard(new Board());
            return ""mapped"";
        }
        catch (NullReferenceException)
        {
            return ""null reference"";
        }
    }
}
");

        Assert.Equal("null reference", output);
    }
}
