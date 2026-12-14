using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class StrictProjectionTests
{
    private const string Models = @"
using System.Collections.Generic;
using AnvilMap;

namespace Sample;

[System.Flags]
public enum LineState { Open = 1, Shipped = 2 }

[MapTo(typeof(LineDto))]
public sealed class Line
{
    public int Id { get; set; }
    public LineState State { get; set; }
}

public sealed class LineDto
{
    public int Id { get; set; }
    public string State { get; set; } = """";
}

public sealed class OrderDto
{
    public int Id { get; set; }
    public List<LineDto> Lines { get; set; } = new();
}

public sealed class InvoiceDto
{
    public int Id { get; set; }
    public List<LineDto> Lines { get; set; } = new();
}
";

    private static string WithOrder(string orderAttribute) => Models + $@"
{orderAttribute}
public sealed class Order
{{
    public int Id {{ get; set; }}
    public List<Line> Lines {{ get; set; }} = new();
}}

[MapTo(typeof(InvoiceDto))]
public sealed class Invoice
{{
    public int Id {{ get; set; }}
    public List<Line> Lines {{ get; set; }} = new();
}}
";

    private const string StrictOwnGap = @"
using AnvilMap;

namespace Sample;

[System.Flags]
public enum Status { Active = 1, Inactive = 2 }

[MapTo(typeof(AccountDto), StrictProjection = true)]
public sealed class Account
{
    public int Id { get; set; }
    public Status Status { get; set; }
}

public sealed class AccountDto
{
    public int Id { get; set; }
    public string Status { get; set; } = """";
}
";

    [Fact]
    public void WithoutStrict_AGapInANestedMapping_IsReportedOnce_AtTheMappingAttribute()
    {
        var result = GeneratorTestHelper.Run(WithOrder("[MapTo(typeof(OrderDto))]"));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        var gap = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM022");
        Assert.Equal(DiagnosticSeverity.Info, gap.Severity);
        Assert.Contains("'State' on 'Sample.Line' -> 'Sample.LineDto'", gap.GetMessage());
        Assert.True(gap.Location.IsInSource);
        Assert.Equal("MapTo(typeof(LineDto))", gap.Location.SourceTree!.GetText().ToString(gap.Location.SourceSpan));
    }

    [Fact]
    public void StrictMapping_AGapInItsOwnProperty_IsAnError_InsteadOfTheInfo()
    {
        var result = GeneratorTestHelper.Run(StrictOwnGap);

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM045");
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM022");
        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM045");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(
            "Property 'Status' on 'Sample.Account' -> 'Sample.AccountDto' is left out of the SQL projection: it converts a [Flags] enum, or one whose members share a value, to string, which a projection can't reproduce. StrictProjection makes this an error. Fix the cause, or set StrictProjection = false on the mapping to accept it.",
            error.GetMessage());
        Assert.Equal("MapTo(typeof(AccountDto), StrictProjection = true)", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
    }

    [Fact]
    public void StrictParent_AGapInANestedMapping_IsAnError_AtTheParentsAttribute()
    {
        var result = GeneratorTestHelper.Run(WithOrder("[MapTo(typeof(OrderDto), StrictProjection = true)]"));

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM045");
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM022");
        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM045");
        Assert.StartsWith(
            "Property 'State' on 'Sample.Line' -> 'Sample.LineDto' is left out of the SQL projection projected by 'Sample.Order' -> 'Sample.OrderDto': it converts a [Flags] enum",
            error.GetMessage());
        Assert.Equal("MapTo(typeof(OrderDto), StrictProjection = true)", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
    }

    [Fact]
    public void ProjectWideStrict_AppliesToEveryMapping()
    {
        var result = GeneratorTestHelper.Run(
            WithOrder("[MapTo(typeof(OrderDto))]"),
            new Dictionary<string, string> { ["AnvilMapStrictProjection"] = "true" });

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM045");
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM022");
        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM045");
        Assert.Contains("'State' on 'Sample.Line' -> 'Sample.LineDto' is left out of the SQL projection:", error.GetMessage());
    }

    [Fact]
    public void ProjectWideStrict_StrictProjectionFalse_AcceptsTheGapsOfThatMapping()
    {
        var result = GeneratorTestHelper.Run(
            StrictOwnGap.Replace("StrictProjection = true", "StrictProjection = false"),
            new Dictionary<string, string> { ["AnvilMapStrictProjection"] = "true" });

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM022");
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM045");
    }

    [Theory]
    [InlineData("false")]
    [InlineData("")]
    public void ProjectWideStrict_OffOrEmpty_LeavesGapsInformational(string value)
    {
        var result = GeneratorTestHelper.Run(
            WithOrder("[MapTo(typeof(OrderDto))]"),
            new Dictionary<string, string> { ["AnvilMapStrictProjection"] = value });

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM022");
    }

    [Fact]
    public void StrictMapping_WithoutGaps_ReportsNothing_AndProjects()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(AccountDto), StrictProjection = true)]
[MapCondition(typeof(AccountDto), nameof(AccountDto.Secret), nameof(CanSee), IncludeInProjection = true)]
public sealed class Account
{
    public int Id { get; set; }
    public bool IsPublic { get; set; }
    public string Secret { get; set; } = """";

    public static bool CanSee(Account source) => source.IsPublic;
}

public sealed class AccountDto
{
    public int Id { get; set; }
    public bool IsPublic { get; set; }
    public string Secret { get; set; } = """";
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id is "AM045" or "AM046" or "AM005");
        Assert.Contains("AccountToAccountDtoProjection = source =>", result.GeneratedSource);
    }

    [Fact]
    public void StrictMapping_ConditionWithoutIncludeInProjection_IsAnError()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapFrom(typeof(Account), StrictProjection = true)]
[MapCondition(typeof(Account), nameof(Secret), nameof(CanSee))]
public sealed class AccountDto
{
    public int Id { get; set; }
    public string Secret { get; set; } = """";

    public static bool CanSee(Account source) => source.IsPublic;
}

public sealed class Account
{
    public int Id { get; set; }
    public bool IsPublic { get; set; }
    public string Secret { get; set; } = """";
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM045");
        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM045");
        Assert.Contains("'Secret' on 'Sample.Account' -> 'Sample.AccountDto' is left out of the SQL projection: it has a [MapCondition] without IncludeInProjection = true.", error.GetMessage());
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM005");
    }

    [Fact]
    public void StrictMapBetween_CyclicGraph_ReportsAM046_InsteadOfAM002()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

public sealed class Category
{
    public int Id { get; set; }
    public Category? Parent { get; set; }
}

public sealed class CategoryDto
{
    public int Id { get; set; }
    public CategoryDto? Parent { get; set; }
}

[MapBetween(typeof(Category), typeof(CategoryDto), StrictProjection = true)]
internal static class CategoryMap { }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM046");
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM002");
        var error = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM046");
        Assert.Equal(
            "No SQL projection was generated for 'Sample.Category' -> 'Sample.CategoryDto': the mapping graph is cyclic. StrictProjection makes this an error. Fix the cause, or set StrictProjection = false on the mapping to accept it.",
            error.GetMessage());
    }

    [Fact]
    public void StrictMapping_ReverseMappingIsStrictToo()
    {
        var result = GeneratorTestHelper.Run(@"
using System.Collections.Generic;
using System.Collections.Immutable;
using AnvilMap;

namespace Sample;

[MapTo(typeof(AccountDto), GenerateReverse = true, StrictProjection = true)]
public sealed class Account
{
    public int Id { get; set; }
    public ImmutableArray<int> Scores { get; set; }
}

public sealed class AccountDto
{
    public int Id { get; set; }
    public List<int> Scores { get; set; } = new();
}
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result, "AM045");
        var reverse = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM045");
        Assert.Contains("'Scores' on 'Sample.AccountDto' -> 'Sample.Account' is left out of the SQL projection: it materializes into", reverse.GetMessage());
    }
}
