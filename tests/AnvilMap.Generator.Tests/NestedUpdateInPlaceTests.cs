using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class NestedUpdateInPlaceTests
{
    private const string OwnerTypes = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

[MapTo(typeof(Owner))]
public sealed class OwnerDto { public string Name { get; set; } = """"; }
public sealed class Owner { public int Id { get; set; } public string Name { get; set; } = """"; }
";

    private static string Run(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);

        return (string)result.Assembly!.GetType("Sample.Scenario")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    [Fact]
    public void OptedIn_MapsOntoExistingInstance_KeepingUnmappedState()
    {
        var output = Run(OwnerTypes + @"
[MapTo(typeof(Dialplan), UpdateNestedInPlace = true)]
public sealed class DialplanDto { public OwnerDto Owner { get; set; } = new(); }
public sealed class Dialplan { public Owner Owner { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var existing = new Owner { Id = 7, Name = ""old"" };
        var entity = new Dialplan { Owner = existing };

        new DialplanDto { Owner = new OwnerDto { Name = ""new"" } }.ToDialplan(entity);

        return $""{ReferenceEquals(entity.Owner, existing)}:{entity.Owner.Id}:{entity.Owner.Name}"";
    }
}
");

        Assert.Equal("True:7:new", output);
    }

    [Fact]
    public void NotOptedIn_StillReplacesNestedInstance()
    {
        var output = Run(OwnerTypes + @"
[MapTo(typeof(Dialplan))]
public sealed class DialplanDto { public OwnerDto Owner { get; set; } = new(); }
public sealed class Dialplan { public Owner Owner { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var existing = new Owner { Id = 7 };
        var entity = new Dialplan { Owner = existing };

        new DialplanDto().ToDialplan(entity);

        return $""{ReferenceEquals(entity.Owner, existing)}:{entity.Owner.Id}"";
    }
}
");

        Assert.Equal("False:0", output);
    }

    [Fact]
    public void NullDestinationIsCreated_NullSourceClearsDestination()
    {
        var output = Run(OwnerTypes + @"
[MapFrom(typeof(DialplanDto), UpdateNestedInPlace = true)]
public sealed class Dialplan { public Owner? Owner { get; set; } }
public sealed class DialplanDto { public OwnerDto? Owner { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var created = new Dialplan();
        new DialplanDto { Owner = new OwnerDto { Name = ""a"" } }.ToDialplan(created);

        var cleared = new Dialplan { Owner = new Owner { Name = ""z"" } };
        new DialplanDto { Owner = null }.ToDialplan(cleared);

        return $""{created.Owner!.Name}|{cleared.Owner == null}"";
    }
}
");

        Assert.Equal("a|True", output);
    }

    [Fact]
    public void FalseCondition_LeavesNestedUntouched_AndOneArgOverloadBuildsFresh()
    {
        var output = Run(OwnerTypes + @"
[MapTo(typeof(Dialplan), UpdateNestedInPlace = true)]
[MapCondition(typeof(Dialplan), nameof(Dialplan.Owner), nameof(HasOwner))]
public sealed class DialplanDto
{
    public OwnerDto Owner { get; set; } = new();
    public bool Apply { get; set; }
    public static bool HasOwner(DialplanDto source) => source.Apply;
}
public sealed class Dialplan { public Owner Owner { get; set; } = new(); public bool Apply { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Dialplan { Owner = new Owner { Name = ""kept"" } };
        new DialplanDto { Owner = new OwnerDto { Name = ""ignored"" } }.ToDialplan(entity);

        var fresh = new DialplanDto { Apply = true, Owner = new OwnerDto { Name = ""fresh"" } }.ToDialplan();

        return $""{entity.Owner.Name}|{fresh.Owner.Name}"";
    }
}
");

        Assert.Equal("kept|fresh", output);
    }

    [Fact]
    public void CombinedWithKeyedCollection_PreservesIdentityAllTheWayDown()
    {
        var output = Run(OwnerTypes + @"
[MapTo(typeof(Rule), UpdateNestedInPlace = true)]
public sealed class RuleDto { public int Id { get; set; } public OwnerDto Owner { get; set; } = new(); }
public sealed class Rule { public int Id { get; set; } public Owner Owner { get; set; } = new(); }

[MapTo(typeof(Dialplan))]
[MapCollectionKey(typeof(Dialplan), nameof(Dialplan.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class DialplanDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Dialplan { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var owner = new Owner { Id = 3, Name = ""old"" };
        var entity = new Dialplan { Rules = { new Rule { Id = 1, Owner = owner } } };

        new DialplanDto { Rules = { new RuleDto { Id = 1, Owner = new OwnerDto { Name = ""new"" } } } }.ToDialplan(entity);

        return $""{ReferenceEquals(entity.Rules.Single().Owner, owner)}:{owner.Id}:{owner.Name}"";
    }
}
");

        Assert.Equal("True:3:new", output);
    }

    [Fact]
    public void NestedMappingWithoutTwoArgOverload_ReportsAM032AndReplaces()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Owner))]
public sealed class OwnerDto { public string Name { get; set; } = """"; }
public sealed record Owner(string Name);

[MapTo(typeof(Dialplan), UpdateNestedInPlace = true)]
public sealed class DialplanDto { public OwnerDto Owner { get; set; } = new(); }
public sealed class Dialplan { public Owner? Owner { get; set; } }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM032" && d.Severity == DiagnosticSeverity.Info && d.GetMessage().Contains("no two-argument overload"));
        Assert.Contains("destination.Owner = source.Owner.ToOwner();", result.GeneratedSource);
    }

    [Fact]
    public void ValueTypeNestedDestination_ReportsAM032()
    {
        var result = GeneratorTestHelper.Run(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Point))]
public sealed class PointDto { public int X { get; set; } }
public struct Point { public int X { get; set; } }

[MapTo(typeof(Shape), UpdateNestedInPlace = true)]
public sealed class ShapeDto { public PointDto Origin { get; set; } = new(); }
public sealed class Shape { public Point Origin { get; set; } }
");

        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM032" && d.GetMessage().Contains("value type"));
    }
}
