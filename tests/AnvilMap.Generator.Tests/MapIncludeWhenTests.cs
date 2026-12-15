using Microsoft.CodeAnalysis;

namespace AnvilMap.Generator.Tests;

public class MapIncludeWhenTests
{
    private const string Model = @"
using System;
using System.Collections.Generic;
using System.Linq;
using AnvilMap;

namespace Sample;

public enum NodeKind { Plain, Menu, Transfer }

[MapTo(typeof(Node)/*MISMATCH*/)]
[MapIncludeWhen(typeof(Node), typeof(MenuNode), nameof(IsMenu)/*MENU*/)]
[MapIncludeWhen(typeof(Node), typeof(TransferNode), nameof(IsTransfer)/*TRANSFER*/)]
[MapTo(typeof(MenuNode))]
[MapTo(typeof(TransferNode))]
public sealed class NodeModel
{
    public int Id { get; set; }
    public NodeKind Kind { get; set; }
    public string Name { get; set; } = """";
    public string Prompt { get; set; } = """";
    public string Target { get; set; } = """";

    public static bool IsMenu(NodeModel model) => model.Kind == NodeKind.Menu;
    public static bool IsTransfer(NodeModel model) => model.Kind == NodeKind.Transfer;
}

public class Node
{
    public int Id { get; set; }
    public string Name { get; set; } = """";
}

public sealed class MenuNode : Node { public string Prompt { get; set; } = """"; }
public sealed class TransferNode : Node { public string Target { get; set; } = """"; }

public static class Show
{
    public static string Node(Node node) => node switch
    {
        MenuNode m => $""Menu{m.Id}:{m.Name}:{m.Prompt}"",
        TransferNode t => $""Transfer{t.Id}:{t.Name}:{t.Target}"",
        _ => $""Node{node.Id}:{node.Name}"",
    };
}

public static class Scenario
{
    private static readonly NodeModel[] Models =
    {
        new() { Id = 1, Kind = NodeKind.Menu, Name = ""m"", Prompt = ""p"" },
        new() { Id = 2, Kind = NodeKind.Transfer, Name = ""t"", Target = ""x"" },
        new() { Id = 3, Kind = NodeKind.Plain, Name = ""n"" },
    };

    public static string MapNew()
        => string.Join("","", Models.Select(m => Show.Node(m.ToNode())));

    public static string MapThroughIMapper()
        => string.Join("","", Models.Select(m => Show.Node(new AnvilMap.AnvilMapService().Map<Node>((object)m))));

    public static string UpdateMatching()
    {
        var menu = new MenuNode { Id = 1, Prompt = ""old"" };
        var updated = Models[0].ToNode(menu);
        return ReferenceEquals(menu, updated) + "":"" + Show.Node(updated);
    }

    public static string UpdateMismatch()
    {
        try
        {
            return Show.Node(Models[1].ToNode(new MenuNode { Id = 2 }));
        }
        catch (InvalidOperationException)
        {
            return ""threw"";
        }
    }
}
";

    private static GeneratorTestResult RunClean(string source)
    {
        var result = GeneratorTestHelper.Run(source);
        GeneratorTestHelper.AssertNoUnexpectedErrors(result);
        Assert.NotNull(result.Assembly);
        Assert.DoesNotContain(result.GeneratorDiagnostics, d => d.Id == "AM051");
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.ToString()));
        return result;
    }

    private static string Invoke(GeneratorTestResult result, string method, string type = "Sample.Scenario")
        => (string)result.Assembly!.GetType(type)!.GetMethod(method)!.Invoke(null, null)!;

    [Fact]
    public void PredicatesPickTheDerivedDestination_AndTheBaseMappingIsTheFallback()
    {
        var result = RunClean(Model);

        Assert.Equal("Menu1:m:p,Transfer2:t:x,Node3:n", Invoke(result, "MapNew"));
        Assert.Equal("Menu1:m:p,Transfer2:t:x,Node3:n", Invoke(result, "MapThroughIMapper"));
    }

    [Fact]
    public void Update_UsesTheMatchingDerivedMapping_AndFollowsOnTypeMismatch()
    {
        var result = RunClean(Model);

        Assert.Equal("True:Menu1:m:p", Invoke(result, "UpdateMatching"));
        Assert.Equal("threw", Invoke(result, "UpdateMismatch"));

        var replacing = RunClean(Model.Replace("/*MISMATCH*/", ", OnTypeMismatch = TypeMismatchBehavior.Replace"));
        Assert.Equal("Transfer2:t:x", Invoke(replacing, "UpdateMismatch"));
    }

    [Fact]
    public void PredicatesComeBeforeTypeTests_InDeclarationOrder()
    {
        var result = RunClean(Model
            .Replace("public static bool IsTransfer(NodeModel model) => model.Kind == NodeKind.Transfer;", "public static bool IsTransfer(NodeModel model) => model.Kind != NodeKind.Plain;") + @"
public static class OrderScenario
{
    public static string Run() => Show.Node(new NodeModel { Id = 1, Kind = NodeKind.Menu }.ToNode());
}
");

        Assert.Equal("Menu1::", Invoke(result, "Run", "Sample.OrderScenario"));
    }

    [Fact]
    public void AbstractDestination_WithNoMatchingPredicate_Throws()
    {
        var result = RunClean(Model.Replace("public class Node", "public abstract class Node") + @"
public static class AbstractScenario
{
    public static string Run()
    {
        try
        {
            return Show.Node(new NodeModel { Kind = NodeKind.Plain }.ToNode());
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains(""[MapIncludeWhen]"") ? ""threw"" : ex.Message;
        }
    }
}
");

        Assert.Equal("threw", Invoke(result, "Run", "Sample.AbstractScenario"));
    }

    [Fact]
    public void PredicateTakingTheContext_ReceivesIt()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

public sealed class Options { public bool Detailed { get; set; } }

[MapTo(typeof(Shape), Context = typeof(Options))]
[MapIncludeWhen(typeof(Shape), typeof(DetailedShape), nameof(WantsDetail))]
[MapTo(typeof(DetailedShape), Context = typeof(Options))]
public sealed class ShapeModel
{
    public string Name { get; set; } = """";
    public static bool WantsDetail(ShapeModel model, Options options) => options.Detailed;
}

public class Shape { public string Name { get; set; } = """"; }
public sealed class DetailedShape : Shape { }

public static class Scenario
{
    public static string Run()
        => new ShapeModel().ToShape(new Options { Detailed = true }).GetType().Name + "","" + new ShapeModel().ToShape(new Options()).GetType().Name;
}
");

        Assert.Equal("DetailedShape,Shape", Invoke(result, "Run"));
    }

    [Fact]
    public void Projection_InlinesThePredicates_WhenAsked()
    {
        var result = RunClean(Model
            .Replace("/*MENU*/", ", InlineInProjection = true")
            .Replace("/*TRANSFER*/", ", InlineInProjection = true") + @"
public static class ProjectionScenario
{
    public static string Run()
        => string.Join("","", new[]
        {
            new NodeModel { Id = 1, Kind = NodeKind.Menu, Name = ""m"", Prompt = ""p"" },
            new NodeModel { Id = 2, Kind = NodeKind.Transfer, Name = ""t"", Target = ""x"" },
            new NodeModel { Id = 3, Name = ""n"" },
        }.AsQueryable().ProjectToNode().ToList().Select(Show.Node));
}
");

        Assert.Equal("Menu1:m:p,Transfer2:t:x,Node3:n", Invoke(result, "Run", "Sample.ProjectionScenario"));
        Assert.Contains("(source).Kind == global::Sample.NodeKind.Menu", result.GeneratedSource!);
    }

    [Fact]
    public void Projection_IsSkippedWithAM050_WhenAPredicateIsntInlined()
    {
        var result = RunClean(Model.Replace("/*MENU*/", ", InlineInProjection = true"));

        var skipped = Assert.Single(result.GeneratorDiagnostics, d => d.Id == "AM050");
        Assert.Contains("its [MapIncludeWhen] predicate 'IsTransfer' isn't inlined", skipped.GetMessage());
        Assert.DoesNotContain("ProjectToNode(", result.GeneratedSource);
    }

    [Theory]
    [InlineData("nameof(IsMenu)/*MENU*/", "\"Missing\"", "has no static bool method 'Missing(Sample.NodeModel)'")]
    [InlineData("[MapTo(typeof(MenuNode))]", "", "there's no mapping from 'Sample.NodeModel' to 'Sample.MenuNode'")]
    [InlineData("public sealed class MenuNode : Node", "public sealed class MenuNode", "'Sample.MenuNode' doesn't derive from 'Sample.Node'")]
    [InlineData("public static bool IsMenu(", "private static bool IsMenu(", "its predicate 'IsMenu' is private or protected")]
    public void InvalidDeclarations_AreReportedAsAM051(string find, string replace, string reason)
    {
        var result = GeneratorTestHelper.Run(Model.Replace(find, replace));

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "AM051" && d.GetMessage().Contains(reason));
    }

    [Fact]
    public void InheritConfiguration_AppliesTheBaseMappingsPropertyConfiguration()
    {
        var result = RunClean(@"
using AnvilMap;

namespace Sample;

[MapTo(typeof(Shape))]
[MapProperty(typeof(Shape), nameof(Title), nameof(Shape.Name))]
[MapIncludeWhen(typeof(Shape), typeof(Circle), nameof(IsCircle), InheritConfiguration = true)]
[MapTo(typeof(Circle))]
public sealed class ShapeModel
{
    public string Title { get; set; } = """";
    public bool Round { get; set; }
    public static bool IsCircle(ShapeModel model) => model.Round;
}

public class Shape { public string Name { get; set; } = """"; }
public sealed class Circle : Shape { }

public static class Scenario
{
    public static string Run()
    {
        var shape = new ShapeModel { Title = ""c"", Round = true }.ToShape();
        return shape.GetType().Name + "":"" + shape.Name;
    }
}
");

        Assert.Equal("Circle:c", Invoke(result, "Run"));
    }
}
