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
[MapTo(typeof(Board), UpdateNestedInPlace = true)]
public sealed class BoardDto { public OwnerDto Owner { get; set; } = new(); }
public sealed class Board { public Owner Owner { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var existing = new Owner { Id = 7, Name = ""old"" };
        var entity = new Board { Owner = existing };

        new BoardDto { Owner = new OwnerDto { Name = ""new"" } }.ToBoard(entity);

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
[MapTo(typeof(Board))]
public sealed class BoardDto { public OwnerDto Owner { get; set; } = new(); }
public sealed class Board { public Owner Owner { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var existing = new Owner { Id = 7 };
        var entity = new Board { Owner = existing };

        new BoardDto().ToBoard(entity);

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
[MapFrom(typeof(BoardDto), UpdateNestedInPlace = true)]
public sealed class Board { public Owner? Owner { get; set; } }
public sealed class BoardDto { public OwnerDto? Owner { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var created = new Board();
        new BoardDto { Owner = new OwnerDto { Name = ""a"" } }.ToBoard(created);

        var cleared = new Board { Owner = new Owner { Name = ""z"" } };
        new BoardDto { Owner = null }.ToBoard(cleared);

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
[MapTo(typeof(Board), UpdateNestedInPlace = true)]
[MapCondition(typeof(Board), nameof(Board.Owner), nameof(HasOwner))]
public sealed class BoardDto
{
    public OwnerDto Owner { get; set; } = new();
    public bool Apply { get; set; }
    public static bool HasOwner(BoardDto source) => source.Apply;
}
public sealed class Board { public Owner Owner { get; set; } = new(); public bool Apply { get; set; } }

public static class Scenario
{
    public static string Run()
    {
        var entity = new Board { Owner = new Owner { Name = ""kept"" } };
        new BoardDto { Owner = new OwnerDto { Name = ""ignored"" } }.ToBoard(entity);

        var fresh = new BoardDto { Apply = true, Owner = new OwnerDto { Name = ""fresh"" } }.ToBoard();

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

[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto { public List<RuleDto> Rules { get; set; } = new(); }
public sealed class Board { public List<Rule> Rules { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var owner = new Owner { Id = 3, Name = ""old"" };
        var entity = new Board { Rules = { new Rule { Id = 1, Owner = owner } } };

        new BoardDto { Rules = { new RuleDto { Id = 1, Owner = new OwnerDto { Name = ""new"" } } } }.ToBoard(entity);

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

[MapTo(typeof(Board), UpdateNestedInPlace = true)]
public sealed class BoardDto { public OwnerDto Owner { get; set; } = new(); }
public sealed class Board { public Owner? Owner { get; set; } }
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

    [Fact]
    public void KeyedUpdatesThreeLevelsDeep_GiveEachItemItsOwnMatchedInstance_WithOneSharedContext()
    {
        var output = Run(@"
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public sealed class Ctx
{
    public List<(int SourceId, Option? Existing)> Seen { get; } = new();
}

[MapTo(typeof(Range), Context = typeof(Ctx))]
public sealed class RangeModel { public int Id { get; set; } public int From { get; set; } }
public sealed class Range { public int Id { get; set; } public int From { get; set; } public string Note { get; set; } = """"; }

[MapTo(typeof(Option), Context = typeof(Ctx))]
[MapCollectionKey(typeof(Option), nameof(Option.Ranges), nameof(RangeModel.Id), nameof(Range.Id))]
[MapCondition(typeof(Option), nameof(Option.Label), nameof(Record))]
public sealed class OptionModel
{
    public int Id { get; set; }
    public string Label { get; set; } = """";
    public List<RangeModel> Ranges { get; set; } = new();

    public static bool Record(OptionModel source, Option? existing, Ctx context)
    {
        context.Seen.Add((source.Id, existing));
        return true;
    }
}
public sealed class Option { public int Id { get; set; } public string Label { get; set; } = """"; public List<Range> Ranges { get; set; } = new(); }

[MapTo(typeof(Node), Context = typeof(Ctx))]
[MapCollectionKey(typeof(Node), nameof(Node.Options), nameof(OptionModel.Id), nameof(Option.Id))]
public sealed class NodeModel { public int Id { get; set; } public List<OptionModel> Options { get; set; } = new(); }
public sealed class Node { public int Id { get; set; } public List<Option> Options { get; set; } = new(); }

[MapTo(typeof(Tree), Context = typeof(Ctx))]
[MapCollectionKey(typeof(Tree), nameof(Tree.Nodes), nameof(NodeModel.Id), nameof(Node.Id))]
public sealed class TreeModel { public List<NodeModel> Nodes { get; set; } = new(); }
public sealed class Tree { public List<Node> Nodes { get; set; } = new(); }

public static class Scenario
{
    public static string Run()
    {
        var range = new Range { Id = 1, From = 1, Note = ""kept"" };
        var first = new Option { Id = 10, Ranges = { range } };
        var second = new Option { Id = 20 };
        var firstRanges = first.Ranges;
        var tree = new Tree { Nodes = { new Node { Id = 1, Options = { first } }, new Node { Id = 2, Options = { second } } } };

        var model = new TreeModel
        {
            Nodes =
            {
                new NodeModel { Id = 1, Options = { new OptionModel { Id = 10, Label = ""a"", Ranges = { new RangeModel { Id = 1, From = 5 }, new RangeModel { Id = 2, From = 6 } } } } },
                new NodeModel { Id = 2, Options = { new OptionModel { Id = 20, Label = ""b"" }, new OptionModel { Id = 30, Label = ""c"" } } },
            },
        };

        var context = new Ctx();
        model.ToTree(tree, context);

        var seen = string.Join("","", context.Seen.Select(s => $""{s.SourceId}:{(ReferenceEquals(s.Existing, first) ? ""first"" : ReferenceEquals(s.Existing, second) ? ""second"" : ""fresh"")}""));
        return $""{seen}|{ReferenceEquals(first.Ranges, firstRanges)}:{ReferenceEquals(first.Ranges[0], range)}:{range.From}:{range.Note}:{first.Ranges.Count}|{first.Label}{second.Label}"";
    }
}
");

        Assert.Equal("10:first,20:second,30:fresh|True:True:5:kept:2|ab", output);
    }
}
